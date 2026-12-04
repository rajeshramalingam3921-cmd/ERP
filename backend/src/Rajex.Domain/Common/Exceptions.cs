namespace Rajex.Domain.Common;

/// <summary>A business rule was violated (HTTP 422).</summary>
public class BusinessRuleException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Resource does not exist or is not visible to the caller (HTTP 404).</summary>
public class NotFoundException(string message) : Exception(message);

/// <summary>Caller is authenticated but not allowed to perform the action (HTTP 403).</summary>
public class ForbiddenException(string message) : Exception(message);

/// <summary>Request conflicts with current state, e.g. duplicates or concurrent edits (HTTP 409).</summary>
public class ConflictException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
