using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// A doctype is accepted when a browser reads it in no-quirks mode, which is the only mode the renderer
/// lays out; the page is then the page the HTML5 doctype gives. Every verdict here is Chrome's
/// <c>document.compatMode</c> for the same doctype ("CSS1Compat" with a no-quirks document mode).
/// </summary>
[TestFixture]
public sealed class DoctypeTests
{
    private const string Document = "<html><head><title>t</title></head><body><table><tr><td><p>Invoice 42</p></td></tr></table></body></html>";

    private static byte[] Pdf(string html, bool strict)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, new PdfOptions { Strict = strict });
        return output.ToArray();
    }

    [TestCase("<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01//EN\" \"http://www.w3.org/TR/html4/strict.dtd\">")]
    [TestCase("<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01//EN\">")]
    [TestCase("<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.0 Strict//EN\" \"http://www.w3.org/TR/xhtml1/DTD/xhtml1-strict.dtd\">")]
    [TestCase("<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.1//EN\" \"http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd\">")]
    [TestCase("<!DOCTYPE html SYSTEM \"about:legacy-compat\">")]
    [TestCase("<!doctype html system 'about:legacy-compat'>")]
    [TestCase("<!DOCTYPE HTML PUBLIC \"-//W3C//DTD XHTML 1.0 Transitional //EN\" \"http://www.w3.org/TR/xhtml1/DTD/xhtml1-transitional.dtd\">",
        Description = "a misspelt identifier is on no list")]
    [TestCase("<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.0 Strict//EN\" \"x\" extra>", Description = "text after the system identifier is ignored")]
    [TestCase("<!DOCTYPE\nhtml\tPUBLIC'-//W3C//DTD HTML 4.01//EN'>")]
    public void ANoQuirksDoctypePrintsAsTheHtml5Doctype(string doctype)
    {
        foreach (var strict in new[] { true, false })
            Assert.That(Pdf(doctype + Document, strict), Is.EqualTo(Pdf("<!DOCTYPE html>" + Document, strict)), doctype);
    }

    [TestCase("<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.0 Transitional//EN\" \"http://www.w3.org/TR/xhtml1/DTD/xhtml1-transitional.dtd\">", Description = "limited-quirks")]
    [TestCase("<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.0 Frameset//EN\" \"http://www.w3.org/TR/xhtml1/DTD/xhtml1-frameset.dtd\">", Description = "limited-quirks")]
    [TestCase("<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01 Transitional//EN\" \"http://www.w3.org/TR/html4/loose.dtd\">", Description = "limited-quirks")]
    [TestCase("<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01 Transitional//EN\">", Description = "quirks without a system identifier")]
    [TestCase("<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 3.2 Final//EN\">")]
    [TestCase("<!DOCTYPE HTML PUBLIC \"-//IETF//DTD HTML 2.0//EN\">")]
    [TestCase("<!DOCTYPE html PUBLIC \"html\">")]
    [TestCase("<!DOCTYPE html SYSTEM \"http://www.ibm.com/data/dtd/v11/ibmxhtml1-transitional.dtd\">")]
    [TestCase("<!DOCTYPE svg>")]
    [TestCase("<!DOCTYPE>")]
    [TestCase("<!DOCTYPE html bogus>")]
    [TestCase("<!DOCTYPE html PUBLIC>")]
    [TestCase("<!DOCTYPE html PUBLIC \"-//W3C//DTD HTML 4.01//EN>")]
    [TestCase("<!DOCTYPE html PUBLIC \"-//W3C//DTD HTML 4.01//EN\" bogus>")]
    [TestCase("<!DOCTYPE html SYSTEM>")]
    public void AQuirksOrLimitedQuirksDoctypeFails(string doctype)
    {
        foreach (var strict in new[] { true, false })
            Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(doctype + Document, strict))!.Code, Is.EqualTo("FPDF1101"), doctype);
    }
}
