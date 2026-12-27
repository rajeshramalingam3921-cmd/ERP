using System.Net;
using System.Net.Sockets;
using System.Text;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Tests.Unit;

public class EmailSenderTests
{
    /// <summary>A minimal SMTP server on loopback that records one message (no TLS, no auth).</summary>
    private static (int Port, Task<string> Received) FakeSmtp()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var task = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            var log = new StringBuilder();
            await writer.WriteLineAsync("220 localhost ESMTP test");
            while (await reader.ReadLineAsync() is { } line)
            {
                log.AppendLine(line);
                if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase)) { await writer.WriteLineAsync("250-localhost"); await writer.WriteLineAsync("250 OK"); }
                else if (line.StartsWith("DATA", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                    while (await reader.ReadLineAsync() is { } d && d != ".") log.AppendLine(d);
                    await writer.WriteLineAsync("250 queued");
                }
                else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase)) { await writer.WriteLineAsync("221 bye"); break; }
                else await writer.WriteLineAsync("250 OK");
            }
            listener.Stop();
            return log.ToString();
        });
        return (port, task);
    }

    [Fact]
    public async Task Smtp_sender_submits_the_message()
    {
        var (port, received) = FakeSmtp();
        var sender = new SmtpEmailSender(new SmtpOptions { Host = "127.0.0.1", Port = port, EnableSsl = false, From = "erp@example.test", FromName = "Vornlo" });
        Assert.True(sender.IsConfigured);
        await sender.SendAsync(new OutgoingEmail("approver@example.test", "Journal JV/1 awaits your approval", "Amount ₹1,000.00"), CancellationToken.None);
        var log = await received.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("MAIL FROM:<erp@example.test>", log);
        Assert.Contains("RCPT TO:<approver@example.test>", log);
        Assert.Contains("Subject:", log);
    }

    /// <summary>A server that takes the connection and never says a word, and one that does not even take it (a port closed by a firewall).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_server_that_does_not_answer_is_given_up(bool takesTheConnection)
    {
        using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        listener.Listen(takesTheConnection ? 10 : 0);
        var others = new List<Socket>();
        if (!takesTheConnection)
            for (var i = 0; i < 4; i++)     // nobody accepts: when the queue is full, the next one gets no answer at all
            {
                others.Add(new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { Blocking = false });
                try { others[i].Connect(listener.LocalEndPoint!); } catch (SocketException) { }
            }
        var sender = new SmtpEmailSender(new SmtpOptions { Host = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndPoint!).Port, From = "erp@example.test", TimeoutSeconds = 1 });
        try
        {
            var gaveUp = await Assert.ThrowsAsync<TimeoutException>(() =>
                sender.SendAsync(new OutgoingEmail("a@example.test", "x", "y"), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(8)));
            Assert.Contains("127.0.0.1", gaveUp.Message);       // the sender's own words, not those of the 8 seconds above
        }
        finally { others.ForEach(o => o.Dispose()); }
    }

    [Fact]
    public async Task Unconfigured_sender_refuses()
    {
        var s = new UnconfiguredEmailSender();
        Assert.False(s.IsConfigured);
        await Assert.ThrowsAsync<EmailNotConfiguredException>(() => s.SendAsync(new OutgoingEmail("a@b.c", "x", "y"), CancellationToken.None));
    }

    [Theory]
    [InlineData(null, null, null, true)]                       // not set at all: fine (channel off)
    [InlineData("smtp.example.test", "erp@example.test", null, true)]
    [InlineData("smtp.example.test", null, null, false)]       // no From
    [InlineData("smtp.example.test", "not-an-address", null, false)]
    [InlineData("smtp.example.test", "erp@example.test", "user", false)]   // user without password
    [InlineData("smtp.example.test", "erp@example.test", null, false, 465)]   // TLS from the first byte, which the sender cannot
    public void Smtp_options_are_validated(string? host, string? from, string? user, bool ok, int port = 587)
    {
        var o = new SmtpOptions { Host = host, From = from, Username = user, Port = port };
        if (ok) o.Validate();
        else Assert.Throws<InvalidOperationException>(o.Validate);
    }
}
