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
        var sender = new SmtpEmailSender(new SmtpOptions { Host = "127.0.0.1", Port = port, EnableSsl = false, From = "erp@example.test", FromName = "Rajex ERP" });
        Assert.True(sender.IsConfigured);
        await sender.SendAsync(new OutgoingEmail("approver@example.test", "Journal JV/1 awaits your approval", "Amount ₹1,000.00"), CancellationToken.None);
        var log = await received.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("MAIL FROM:<erp@example.test>", log);
        Assert.Contains("RCPT TO:<approver@example.test>", log);
        Assert.Contains("Subject:", log);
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
    public void Smtp_options_are_validated(string? host, string? from, string? user, bool ok)
    {
        var o = new SmtpOptions { Host = host, From = from, Username = user };
        if (ok) o.Validate();
        else Assert.Throws<InvalidOperationException>(o.Validate);
    }
}
