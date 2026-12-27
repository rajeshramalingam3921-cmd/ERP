using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Rajex.Tests.Unit;

/// <summary>
/// Reads the server's source code and lists the sentences it can say to a reader: refusals (the message of a domain exception), explanations
/// (values of a [ServerText] property, titles of error answers, health checks), notifications, and the templates of <c>ServerText.Say</c>.
/// Alternatives ("a ? b : c", switches), variables, parameters, label methods and lists are followed to where the words are written, and
/// values get samples, so that a test can ask the real engine whether it knows the finished sentence. What cannot be followed (data, names,
/// notes) counts as a value.
/// </summary>
internal sealed class SourceTexts
{
    /// <summary>A sentence as a reader could see it. Values that are texts are "Q7" in the first form and a number in the second.</summary>
    public sealed record Sentence(string Text, string WithNumbers, string At);

    private static readonly string[] CodeFirst = ["BusinessRuleException", "ConflictException", "GstPortalException", "BankingProviderException", "AiProviderException"];
    private static readonly string[] MessageOnly = ["NotFoundException", "ForbiddenException", "UnauthorizedAccessException", "TwoFactorUnavailableException"];
    /// <summary>Methods whose result holds the text they are called on.</summary>
    private static readonly HashSet<string> Same =
        ["Truncate", "Trim", "TrimEnd", "TrimStart", "ToList", "ToArray", "Distinct", "Where", "Order", "OrderBy", "Take", "First", "FirstOrDefault", "ToString", "ToLowerInvariant", "Append", "Prepend", "Concat"];
    private static readonly string[] Usings =
    [
        "System", "System.IO", "System.Linq", "System.Net.Http", "System.Net.Http.Json", "System.Threading", "System.Threading.Tasks", "System.Collections.Generic",
        "Microsoft.AspNetCore.Builder", "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Http", "Microsoft.AspNetCore.Routing", "Microsoft.Extensions.Configuration",
        "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Hosting", "Microsoft.Extensions.Logging", "Rajex.Infrastructure.Localization",
    ];

    private readonly CSharpCompilation code;
    private readonly ConcurrentDictionary<SyntaxTree, SemanticModel> models = [];
    private readonly ILookup<string, InvocationExpressionSyntax> calls;
    /// <summary>list.Add(…) by the name of the list.</summary>
    private readonly ILookup<string, InvocationExpressionSyntax> added;
    private readonly ILookup<string, AssignmentExpressionSyntax> assignments;
    /// <summary>new T(…) by the name of T, also where the code only says new(…).</summary>
    private readonly ILookup<string, BaseObjectCreationExpressionSyntax> made;
    /// <summary>What the parameters stand for while the body of a called method is read.</summary>
    private readonly Dictionary<ISymbol, List<ExpressionSyntax>> given = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ISymbol, List<ExpressionSyntax>> kept = new(SymbolEqualityComparer.Default);

    public IReadOnlyList<Sentence> Refusals { get; }
    public IReadOnlyList<Sentence> Explanations { get; }
    /// <summary>Titles and bodies of notifications.</summary>
    public IReadOnlyList<Sentence> Notices { get; }
    /// <summary>Template of <c>Say</c> or <c>SayIn</c> → where it is used.</summary>
    public IReadOnlyDictionary<string, string> Phrases { get; }
    /// <summary>What such a template is given for a {0:word}, and the words of <c>ServerText.Word</c> → where.</summary>
    public IReadOnlyDictionary<string, string> Words { get; }

    public SourceTexts(string sources)
    {
        var options = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj|Migrations)[\\/]"))
            .AsParallel().Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), options, f)).ToList();
        trees.Add(CSharpSyntaxTree.ParseText(string.Concat(Usings.Select(u => $"global using global::{u};\n")), options));
        code = CSharpCompilation.Create("sources", trees, References(), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var nodes = trees.AsParallel().SelectMany(t => t.GetRoot().DescendantNodes()).OrderBy(n => n.SyntaxTree.FilePath, StringComparer.Ordinal).ThenBy(n => n.SpanStart).ToList();
        calls = nodes.OfType<InvocationExpressionSyntax>().ToLookup(c => NameOf(c.Expression));
        added = calls["Add"].Concat(calls["AddRange"]).Concat(calls["Insert"]).Where(c => c.Expression is MemberAccessExpressionSyntax).ToLookup(c => NameOf(On(c)!));
        assignments = nodes.OfType<AssignmentExpressionSyntax>().ToLookup(a => NameOf(a.Left));
        made = nodes.OfType<BaseObjectCreationExpressionSyntax>().AsParallel().AsOrdered()
            .Select(c => (c, name: c is ObjectCreationExpressionSyntax o ? o.Type.ToString().Split('.')[^1].Split('<')[0] : Model(c).GetTypeInfo(c).Type?.Name ?? "")).ToLookup(x => x.name, x => x.c);

        Refusals = Said(CodeFirst.SelectMany(n => made[n].Select(c => (c, at: 1))).Concat(MessageOnly.SelectMany(n => made[n].Select(c => (c, at: 0))))
            .Where(x => x.c.ArgumentList?.Arguments.Count > x.at).Select(x => x.c.ArgumentList!.Arguments[x.at].Expression)
            .Concat(nodes.OfType<PrimaryConstructorBaseTypeSyntax>().Where(b => b.Parent?.Parent is ClassDeclarationSyntax { Identifier.Text: "UpdateRequiredException" }).Select(b => b.ArgumentList.Arguments[0].Expression)));
        Explanations = Said(Flagged().Concat(Titles(nodes)));
        Notices = Said(code.GetSymbolsWithName("Notification", SymbolFilter.Type).OfType<INamedTypeSymbol>().SelectMany(t => t.GetMembers("Title").Concat(t.GetMembers("Body"))).SelectMany(Values));
        var said = Templates().ToList();
        Phrases = said.GroupBy(x => x.Template).ToDictionary(g => g.Key, g => At(g.First().Call));
        // a method that only passes its values on hands over one array; those who call it are here themselves
        Words = said.SelectMany(x => Regex.Matches(x.Template, @"\{(\d+):word\}").Select(h => x.Values.ElementAtOrDefault(int.Parse(h.Groups[1].Value))?.Expression)).OfType<ExpressionSyntax>()
            .Concat(calls["Word"].Where(c => Symbol(c)?.ContainingType.Name == "ServerText").Select(c => c.ArgumentList.Arguments[0].Expression))
            .SelectMany(e => Samples(e, new()).OfType<string>().Select(word => (word, e))).GroupBy(x => x.word).ToDictionary(g => g.Key, g => At(g.First().e));
    }

    // ── Where something is said ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What is given to a property marked [ServerText], in the constructor, an initializer or a "with".</summary>
    private IEnumerable<ExpressionSyntax> Flagged()
    {
        var flagged = code.GetSymbolsWithName(_ => true, SymbolFilter.Type).OfType<INamedTypeSymbol>()
            .SelectMany(t => t.GetMembers().OfType<IPropertySymbol>()).Where(p => p.GetAttributes().Any(a => a.AttributeClass?.Name == "ServerTextAttribute" && a.NamedArguments.IsEmpty));
        return flagged.SelectMany(p => Values(p));
    }

    /// <summary>The calls of <c>Say</c> and <c>SayIn</c> with the templates they may use.</summary>
    private IEnumerable<(string Template, ArgumentSyntax[] Values, InvocationExpressionSyntax Call)> Templates() =>
        from c in calls["Say"].Concat(calls["SayIn"])
        let first = NameOf(c.Expression) == "Say" ? 0 : 1
        where c.ArgumentList.Arguments.Count > first
        from l in Origins(c.ArgumentList.Arguments[first].Expression, []).OfType<LiteralExpressionSyntax>()
        select (l.Token.ValueText, c.ArgumentList.Arguments.Skip(first + 1).ToArray(), c);

    /// <summary>Titles of error answers, messages of validation attributes and results of health checks.</summary>
    private IEnumerable<ExpressionSyntax> Titles(List<SyntaxNode> nodes)
    {
        foreach (var c in new[] { "Healthy", "Degraded", "Unhealthy" }.SelectMany(n => calls[n])) if (c.ArgumentList.Arguments.FirstOrDefault() is { } a) yield return a.Expression;
        foreach (var a in nodes.OfType<AttributeArgumentSyntax>()) if (a.NameEquals?.Name.Identifier.Text == "ErrorMessage") yield return a.Expression;
        foreach (var c in calls["ForReader"]) yield return c.ArgumentList.Arguments[0].Expression;
        // the status, code and title an exception is answered with
        foreach (var t in nodes.OfType<TupleExpressionSyntax>()) if (t.Arguments is [{ Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NumericLiteralExpression } }, _, { } title]) yield return title.Expression;
    }

    // ── Finished sentences ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    private List<Sentence> Said(IEnumerable<ExpressionSyntax> said)
    {
        var found = new Dictionary<string, Sentence>();
        var seen = new HashSet<SyntaxNode>();
        var next = new Queue<ExpressionSyntax>(said);
        while (next.TryDequeue(out var e))
            foreach (var origin in Origins(e, []))
            {
                if (!seen.Add(origin) || !IsText(origin)) continue;
                foreach (var way in Parts(origin))
                {
                    var values = way.Select(p => p is string s ? [s] : Samples((ExpressionSyntax)p, next)).ToList();
                    if (!way.Any(p => p is string s && Regex.IsMatch(s, "[a-z]{2,}"))) continue;
                    // every value once with each word it can hold, the other values with their first
                    for (var i = 0; i < values.Count; i++)
                        for (var j = i == 0 ? 0 : 1; j < values[i].Count; j++)
                        {
                            string With(string text) => string.Concat(values.Select((v, k) => (k == i ? v[j] : v[0]) ?? text));
                            var first = With("Q7");
                            found.TryAdd(first, new Sentence(first, With("12"), At(origin)));
                        }
                }
            }
        return [.. found.Values];
    }

    /// <summary>What a value may look like: the names of an enum, a date, a number or the words the code gives it; null for a text that is not known here.</summary>
    private List<string?> Samples(ExpressionSyntax x, Queue<ExpressionSyntax> next)
    {
        var format = (x.Parent as InterpolationSyntax)?.FormatClause?.FormatStringToken.ValueText;
        var lower = false;
        while (true)
        {
            if (x is ParenthesizedExpressionSyntax p) x = p.Expression;
            else if (x is PostfixUnaryExpressionSyntax u) x = u.Operand;
            else if (x is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "ToString" or "ToLowerInvariant" } m } c)
            {
                if (m.Name.Identifier.Text == "ToLowerInvariant") lower = true;
                else format ??= (c.ArgumentList.Arguments.FirstOrDefault()?.Expression as LiteralExpressionSyntax)?.Token.ValueText;
                x = m.Expression;
            }
            else break;
        }
        string Cased(string s) => lower ? s.ToLowerInvariant() : s;
        var type = Model(x).GetTypeInfo(x).Type;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n) type = n.TypeArguments[0];
        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum }) return type.GetMembers().OfType<IFieldSymbol>().Select(f => (string?)Cased(f.Name)).ToList();
        if (type?.Name is "DateOnly" or "DateTime" or "DateTimeOffset") return [new DateTime(2026, 12, 24).ToString(format ?? "yyyy-MM-dd", CultureInfo.InvariantCulture)];
        if (type?.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_Decimal or SpecialType.System_Double) return ["12"];
        var words = new List<string?>();
        foreach (var origin in Origins(x, []))
            if (origin is LiteralExpressionSyntax { Token.ValueText: var word } l && !(IsText(l) && Regex.IsMatch(word, "[.!?]$")))
            {
                // "" is what a property holds before it gets its value
                if (!l.IsKind(SyntaxKind.NullLiteralExpression) && word.Length > 0) words.Add(IsCode(word) ? null : Cased(word));
            }
            else
            {
                if (IsText(origin)) next.Enqueue(origin);       // a sentence inside the sentence: looked at by itself
                words.Add(null);
            }
        return words.Count > 0 ? words.Distinct().ToList() : [null];
    }

    /// <summary>A permission, time zone, date format or language: the reader needs it as it is.</summary>
    private static bool IsCode(string s) => Regex.IsMatch(s, @"^(\S*[./_]\S*|[dMy /.-]+|[a-z]{2})$");

    /// <summary>The alternatives of a text put together from fixed parts (string) and values (expression).</summary>
    private List<List<object>> Parts(ExpressionSyntax e)
    {
        switch (e)
        {
            case ParenthesizedExpressionSyntax p: return Parts(p.Expression);
            case LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression): return [[l.Token.ValueText]];
            case InterpolatedStringExpressionSyntax i:
                List<List<object>> all = [[]];
                foreach (var c in i.Contents)
                    all = Join(all, c is InterpolatedStringTextSyntax t ? [[t.TextToken.ValueText.Replace("{{", "{").Replace("}}", "}")]] : Parts(((InterpolationSyntax)c).Expression));
                return all;
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression): return Join(Parts(b.Left), Parts(b.Right));
            case ConditionalExpressionSyntax c when IsText(c): return [.. Parts(c.WhenTrue), .. Parts(c.WhenFalse)];
            case SwitchExpressionSyntax s when IsText(s): return s.Arms.SelectMany(a => Parts(a.Expression)).ToList();
        }
        // a variable that holds a piece of the sentence: var more = n > 1 ? $" (and {n - 1} more)" : "";
        if (Symbol(e) is ILocalSymbol local && local.DeclaringSyntaxReferences[0].GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } v } && IsText(v)) return Parts(v);
        return [[e]];
    }

    private static List<List<object>> Join(List<List<object>> a, List<List<object>> b) => a.SelectMany(x => b.Select(y => x.Concat(y).ToList())).ToList();

    private static bool IsText(ExpressionSyntax e) => e switch
    {
        ParenthesizedExpressionSyntax p => IsText(p.Expression),
        LiteralExpressionSyntax l => l.IsKind(SyntaxKind.StringLiteralExpression),
        InterpolatedStringExpressionSyntax => true,
        ConditionalExpressionSyntax c => IsText(c.WhenTrue) || IsText(c.WhenFalse),
        BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) => IsText(b.Left) || IsText(b.Right),
        SwitchExpressionSyntax s => s.Arms.Any(a => IsText(a.Expression)),
        _ => false,
    };

    // ── Following a value to where it is written ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The texts and tuples an expression can stand for. What cannot be followed any further (data) stands for itself.</summary>
    private List<ExpressionSyntax> Origins(ExpressionSyntax e, HashSet<SyntaxNode> path)
    {
        if (!path.Add(e)) return [];
        try { return Followed(e, path) is { Count: > 0 } found ? found : [e]; }
        finally { path.Remove(e); }
    }

    private List<ExpressionSyntax> Many(IEnumerable<ExpressionSyntax> from, HashSet<SyntaxNode> path) => from.SelectMany(x => Origins(x, path)).ToList();

    private List<ExpressionSyntax> Followed(ExpressionSyntax e, HashSet<SyntaxNode> path)
    {
        switch (e)
        {
            case ParenthesizedExpressionSyntax p: return Origins(p.Expression, path);
            case PostfixUnaryExpressionSyntax u: return Origins(u.Operand, path);
            case AwaitExpressionSyntax a: return Origins(a.Expression, path);
            case CastExpressionSyntax c: return Origins(c.Expression, path);
            case ConditionalExpressionSyntax c: return Many([c.WhenTrue, c.WhenFalse], path);
            case SwitchExpressionSyntax s:
                // "_ => s": what another arm answers for does not come through here
                var others = s.Arms.SelectMany(a => a.Pattern.DescendantNodesAndSelf().OfType<ConstantPatternSyntax>()).Select(c => (c.Expression as LiteralExpressionSyntax)?.Token.ValueText).ToHashSet();
                return s.Arms.SelectMany(a => Origins(a.Expression, path).Where(o => a.Expression.ToString() != s.GoverningExpression.ToString() || !others.Contains((o as LiteralExpressionSyntax)?.Token.ValueText ?? "\0"))).ToList();
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.CoalesceExpression): return Many([b.Left, b.Right], path);
            case LiteralExpressionSyntax l: return l.IsKind(SyntaxKind.StringLiteralExpression) ? [l] : [];
            case InterpolatedStringExpressionSyntax or TupleExpressionSyntax: return [e];
            case BinaryExpressionSyntax b: return IsText(b) ? [b] : [];
            case CollectionExpressionSyntax c: return Many(c.Elements.Select(x => x is ExpressionElementSyntax i ? i.Expression : ((SpreadElementSyntax)x).Expression), path);
            case ImplicitArrayCreationExpressionSyntax a: return Many(a.Initializer.Expressions, path);
            case BaseObjectCreationExpressionSyntax n:
                // new List { a, b } and new Dictionary { ["key"] = a }; the properties of an object are read through Values
                return Many((n.ArgumentList?.Arguments.Select(a => a.Expression) ?? []).Concat(n.Initializer?.Expressions.Where(x => x is not AssignmentExpressionSyntax { Left: not ImplicitElementAccessSyntax })
                    .Select(x => (x as AssignmentExpressionSyntax)?.Right ?? x) ?? []), path);
            case LambdaExpressionSyntax l: return l.ExpressionBody is { } body ? Origins(body, path) : Many(Results(l), path);
            case InvocationExpressionSyntax call: return Called(call, path);
            case ConditionalAccessExpressionSyntax c:
                if (c.WhenNotNull is InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax then } && Same.Contains(then.Name.Identifier.Text)) return Origins(c.Expression, path);
                return Element(c.Expression, Symbol(c.WhenNotNull), path) ?? Origins(c.WhenNotNull, path);
            case MemberAccessExpressionSyntax m when Element(m.Expression, Symbol(m), path) is { } element: return element;
        }
        switch (Symbol(e))
        {
            case IParameterSymbol p when given.TryGetValue(p, out var arguments): return Many(arguments, path);
            case IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: not MethodKind.AnonymousFunction } m } p: return Many(Callers(m, p), path);
            case ILocalSymbol local: return [.. Many(Written(local), path), .. Unpacked(local, path), .. Found(local, path)];
            case { Name: "Narration" }: return [];       // the books are kept in English
            case IFieldSymbol or IPropertySymbol when Symbol(e) is { DeclaringSyntaxReferences.Length: > 0 } s: return Many(Values(s), path);
        }
        return [];
    }

    private List<ExpressionSyntax> Called(InvocationExpressionSyntax call, HashSet<SyntaxNode> path)
    {
        var name = NameOf(call.Expression);
        var arguments = call.ArgumentList.Arguments;
        if (On(call) is { } on)
        {
            if (name == "Join" && on.ToString() == "string") return Origins(arguments[1].Expression, path);
            if (name is "Select" or "SelectMany") return Origins(arguments[0].Expression, path);
            if (name == "ToDictionary" && arguments.Count > 1) return Origins(arguments[1].Expression, path);
            if (name == "GetValueOrDefault") return Many([on, .. arguments.Skip(1).Select(a => a.Expression)], path);
            if (Same.Contains(name)) return Many([on, .. name is "Append" or "Prepend" or "Concat" ? arguments.Select(a => a.Expression) : []], path);
        }
        if (Symbol(call) is not IMethodSymbol m || Declared(m) is not { } body) return [];
        // the body is read with what this call hands over, not with what every caller does
        var extension = m.ReducedFrom is not null;
        var parameters = (m.ReducedFrom ?? m).OriginalDefinition.Parameters;
        var before = parameters.Where(given.ContainsKey).ToDictionary(p => p, p => given[p], (IEqualityComparer<IParameterSymbol>)SymbolEqualityComparer.Default);
        foreach (var p in parameters) given[p] = extension && p.Ordinal == 0 ? [On(call)!] : Arguments(call.ArgumentList, p, extension ? 1 : 0).ToList();
        try { return Many(Results(body), path); }
        finally { foreach (var p in parameters) if (before.TryGetValue(p, out var was)) given[p] = was; else given.Remove(p); }
    }

    /// <summary>x.Reason, where x is a tuple.</summary>
    private List<ExpressionSyntax>? Element(ExpressionSyntax tuple, ISymbol? field, HashSet<SyntaxNode> path) =>
        field is IFieldSymbol { ContainingType: { IsTupleType: true } type } f && type.TupleElements.IndexOf(type.TupleElements.First(x => x.Name == f.Name)) is var at ? At(tuple, at, path) : null;

    private List<ExpressionSyntax> At(ExpressionSyntax tuple, int index, HashSet<SyntaxNode> path) =>
        Many(Origins(tuple, path).OfType<TupleExpressionSyntax>().Where(t => t.Arguments.Count > index).Select(t => t.Arguments[index].Expression), path);

    /// <summary>var (code, reason) = Check(…);</summary>
    private List<ExpressionSyntax> Unpacked(ILocalSymbol local, HashSet<SyntaxNode> path) =>
        local.DeclaringSyntaxReferences[0].GetSyntax() is SingleVariableDesignationSyntax { Parent: ParenthesizedVariableDesignationSyntax { Parent: DeclarationExpressionSyntax { Parent: AssignmentExpressionSyntax a } } all } one
            ? At(a.Right, all.Variables.IndexOf(one), path) : [];

    /// <summary>names.TryGetValue(key, out var name); reason is { } why</summary>
    private List<ExpressionSyntax> Found(ILocalSymbol local, HashSet<SyntaxNode> path) => local.DeclaringSyntaxReferences[0].GetSyntax().Parent switch
    {
        DeclarationExpressionSyntax { Parent: ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax call } } when NameOf(call.Expression) == "TryGetValue" && On(call) is { } map => Origins(map, path),
        PatternSyntax { Parent: IsPatternExpressionSyntax given } => Origins(given.Expression, path),
        _ => [],
    };

    private static SyntaxNode? Declared(IMethodSymbol m) => (m.ReducedFrom ?? m).OriginalDefinition.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();

    private static IEnumerable<ExpressionSyntax> Results(SyntaxNode method) =>
        method switch { MethodDeclarationSyntax m => m.ExpressionBody, LocalFunctionStatementSyntax l => l.ExpressionBody, _ => null } is { } arrow ? [arrow.Expression]
            : method.DescendantNodes(n => n == method || n is not (LocalFunctionStatementSyntax or LambdaExpressionSyntax)).OfType<ReturnStatementSyntax>().Where(r => r.Expression is not null).Select(r => r.Expression!);

    /// <summary>Everything a field or property is given anywhere in the code, also through the constructor of a record.</summary>
    private List<ExpressionSyntax> Values(ISymbol s)
    {
        if (kept.TryGetValue(s, out var known)) return known;
        kept[s] = [];
        if (s.DeclaringSyntaxReferences[0].GetSyntax() is PropertyDeclarationSyntax { ExpressionBody: { } shown }) return kept[s] = [shown.Expression];
        var all = Written(s).ToList();
        foreach (var c in made[s.ContainingType.Name])
            if (Symbol(c) is IMethodSymbol m && SymbolEqualityComparer.Default.Equals(m.ContainingType, s.ContainingType) && m.Parameters.FirstOrDefault(p => p.Name == s.Name) is { } p) all.AddRange(Arguments(c.ArgumentList, p));
        return kept[s] = all;
    }

    /// <summary>What a variable, field or property is given where it is declared and later on, and what is added to it when it is a list.</summary>
    private IEnumerable<ExpressionSyntax> Written(ISymbol s) =>
        new[] { s.DeclaringSyntaxReferences[0].GetSyntax() switch { VariableDeclaratorSyntax v => v.Initializer?.Value, PropertyDeclarationSyntax p => p.Initializer?.Value, ForEachStatementSyntax f => f.Expression, _ => null } }.OfType<ExpressionSyntax>()
            .Concat(assignments[s.Name].Where(a => Is(a.Left, s)).Select(a => a.Right))
            .Concat(added[s.Name].Where(c => Is(On(c)!, s)).Select(c => c.ArgumentList.Arguments[^1].Expression));

    private IEnumerable<ExpressionSyntax> Callers(IMethodSymbol m, IParameterSymbol p) =>
        m.MethodKind == MethodKind.Constructor ? made[m.ContainingType.Name].Where(c => Is(c, m)).SelectMany(c => Arguments(c.ArgumentList, p)) : calls[m.Name].Where(c => Is(c, m)).SelectMany(c => Arguments(c.ArgumentList, p));

    /// <summary>What a call hands over for a parameter: one expression, or several for "params". <paramref name="shift"/> 1: "this" is not in the list.</summary>
    private static IEnumerable<ExpressionSyntax> Arguments(ArgumentListSyntax? list, IParameterSymbol p, int shift = 0)
    {
        var at = p.Ordinal - shift;
        if (list?.Arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.Text == p.Name) is { } named) return [named.Expression];
        if (list?.Arguments.Count > at && list.Arguments[at].NameColon is null) return list.Arguments.Skip(at).Take(p.IsParams ? int.MaxValue : 1).Select(a => a.Expression);
        return p.HasExplicitDefaultValue && p.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is ParameterSyntax { Default.Value: { } value } ? [value] : [];
    }

    // ── Reading the code ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static ExpressionSyntax? On(InvocationExpressionSyntax call) => (call.Expression as MemberAccessExpressionSyntax)?.Expression;
    private static string NameOf(ExpressionSyntax e) => e switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
        MemberBindingExpressionSyntax b => b.Name.Identifier.Text,
        SimpleNameSyntax s => s.Identifier.Text,
        PostfixUnaryExpressionSyntax u => NameOf(u.Operand),
        _ => "",
    };
    private SemanticModel Model(SyntaxNode n) => models.GetOrAdd(n.SyntaxTree, t => code.GetSemanticModel(t));
    private ISymbol? Symbol(ExpressionSyntax e) => Model(e).GetSymbolInfo(e).Symbol;
    private bool Is(ExpressionSyntax e, ISymbol s) => Symbol(e) is { } x && SymbolEqualityComparer.Default.Equals(((x as IMethodSymbol)?.ReducedFrom ?? x).OriginalDefinition, s.OriginalDefinition);
    private static string At(SyntaxNode n) => $"{Path.GetFileName(n.SyntaxTree.FilePath)}:{n.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";

    /// <summary>The libraries the sources use: those next to the tests and the shared frameworks the tests run on.</summary>
    private static IEnumerable<MetadataReference> References() =>
        new[] { AppContext.BaseDirectory, Path.GetDirectoryName(typeof(object).Assembly.Location)!, Path.GetDirectoryName(typeof(Microsoft.AspNetCore.Http.HttpContext).Assembly.Location)! }
            .Distinct().SelectMany(d => Directory.GetFiles(d, "*.dll")).Where(f => !Path.GetFileName(f).StartsWith("Rajex.")).GroupBy(Path.GetFileName).Select(g => g.First())
            .Where(IsManaged).Select(f => MetadataReference.CreateFromFile(f));
    private static bool IsManaged(string file) { try { System.Reflection.AssemblyName.GetAssemblyName(file); return true; } catch (BadImageFormatException) { return false; } }
}
