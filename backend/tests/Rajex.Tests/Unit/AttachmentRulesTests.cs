using System.Text;
using Rajex.Infrastructure.Services.Attachments;

namespace Rajex.Tests.Unit;

public class AttachmentRulesTests
{
    [Theory]
    [InlineData("bill.pdf", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, true)]
    [InlineData("bill.PDF", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, true)]
    [InlineData("bill.pdf", new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, false)]
    [InlineData("photo.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 }, true)]
    [InlineData("photo.jpg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, true)]
    [InlineData("photo.jpeg", new byte[] { 0x89, 0x50, 0x4E, 0x47 }, false)]
    [InlineData("book.xlsx", new byte[] { 0x50, 0x4B, 0x03, 0x04 }, true)]
    [InlineData("memo.docx", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, false)]
    [InlineData("data.csv", new byte[] { 0x61, 0x2C, 0x62, 0x0D, 0x0A }, true)]
    [InlineData("note.txt", new byte[] { 0x61, 0x00, 0x62 }, false)]
    public void Extension_and_content_must_agree(string name, byte[] head, bool ok)
    {
        var type = FileTypes.ForName(name);
        Assert.NotNull(type);
        Assert.Equal(ok, FileTypes.Matches(type!, head));
    }

    [Theory]
    [InlineData("run.exe")]
    [InlineData("page.html")]
    [InlineData("image.svg")]
    [InlineData("noextension")]
    public void Unlisted_types_are_refused(string name) => Assert.Null(FileTypes.ForName(name));

    [Theory]
    [InlineData("C:\\Users\\x\\bill.pdf", "bill.pdf")]
    [InlineData("../../etc/passwd.txt", "passwd.txt")]
    [InlineData("a<b>:\"c|d?*.pdf", "abcd.pdf")]
    [InlineData("   ", "file")]
    public void Names_are_cleaned(string input, string expected) => Assert.Equal(expected, FileTypes.CleanName(input));

    [Fact]
    public void Long_names_keep_their_extension()
    {
        var name = FileTypes.CleanName(new string('a', 400) + ".pdf");
        Assert.True(name.Length <= 150);
        Assert.EndsWith(".pdf", name);
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("/etc/passwd")]
    [InlineData("a/../../b")]
    [InlineData("a\\b")]
    [InlineData("a/b.txt")]
    [InlineData("")]
    public void Storage_keys_cannot_escape_the_root(string key)
    {
        var root = Path.Combine(Path.GetTempPath(), "rajex-keys-" + Guid.NewGuid().ToString("N"));
        try { Assert.Throws<ArgumentException>(() => new LocalFileStorage(root).PathFor(key)); }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Local_storage_round_trips_and_never_overwrites()
    {
        var root = Path.Combine(Path.GetTempPath(), "rajex-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var s = new LocalFileStorage(root);
            var bytes = Encoding.UTF8.GetBytes("hello");
            await s.SaveAsync("c1/2026/06/abc", new MemoryStream(bytes), default);
            await using (var r = await s.OpenReadAsync("c1/2026/06/abc", default))
            {
                var ms = new MemoryStream();
                await r.CopyToAsync(ms);
                Assert.Equal(bytes, ms.ToArray());
            }
            await Assert.ThrowsAsync<IOException>(() => s.SaveAsync("c1/2026/06/abc", new MemoryStream(bytes), default));
            Assert.Empty(Directory.GetFiles(root, "*.tmp-*", SearchOption.AllDirectories));
        }
        finally { Directory.Delete(root, true); }
    }
}
