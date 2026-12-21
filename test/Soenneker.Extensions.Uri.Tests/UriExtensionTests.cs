using Soenneker.Tests.Unit;
using System.Threading;

namespace Soenneker.Extensions.Uri.Tests;

public class UriExtensionTests : UnitTest
{
    [Test]
    public async System.Threading.Tasks.ValueTask ReplaceLastSegment_EscapesSegmentData(CancellationToken cancellationToken)
    {
        var uri = new System.Uri("https://example.com/api/old?download=1#result");

        System.Uri result = uri.ReplaceLastSegment("folder/report?.pdf");

        await Assert.That(result.AbsoluteUri).IsEqualTo("https://example.com/api/folder%2Freport%3F.pdf?download=1#result");
    }

    [Test]
    public async System.Threading.Tasks.ValueTask ReplaceLastSegment_RejectsDotDotNavigation(CancellationToken cancellationToken)
    {
        var uri = new System.Uri("https://example.com/api/old");
        var threw = false;

        try
        {
            uri.ReplaceLastSegment("..");
        }
        catch (System.UriFormatException)
        {
            threw = true;
        }

        await Assert.That(threw).IsTrue();
    }

    [Test]
    public async System.Threading.Tasks.ValueTask ReplaceLastSegment_MatchesFrameworkEscaping()
    {
        const string prefix = "https://example.com/api/";
        var uri = new System.Uri(prefix + "old?download=1#result");
        string[] segments =
        [
            "A-Z_a.b~9", "a/b%20c?d#e", "\u00e9 \u2615\U0001F680", "broken\ud800",
            new string('x', 127) + "&", new string('\u2615', 129), new string('a', 500) + "?" + new string('b', 500)
        ];

        foreach (string segment in segments)
        {
            string expected = prefix + System.Uri.EscapeDataString(segment) + "?download=1#result";
            await Assert.That(uri.ReplaceLastSegment(segment).OriginalString).IsEqualTo(expected);
        }
    }

    [Test]
    public async System.Threading.Tasks.ValueTask ReplaceLastSegment_ReusesUnchangedEscapedUri()
    {
        var uri = new System.Uri("https://example.com/a%20b");
        await Assert.That(ReferenceEquals(uri, uri.ReplaceLastSegment("a b"))).IsTrue();
    }
}
