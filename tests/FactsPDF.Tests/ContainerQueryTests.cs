using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// @container: container-type is always normal, so no element is a size container and a size query
/// (with or without a container name, negated or combined) finds no query container and never holds,
/// for any element, as in Chrome. The block is validated and dropped: the page is byte-identical to
/// the page without it. Style and scroll-state queries, which would be evaluated, fail; so does a block
/// that declares layers or other at-rules.
/// </summary>
[TestFixture]
public sealed class ContainerQueryTests
{
    private const string Body = "<div class=a><p class=b>T</p></div><p>E</p>";

    private static byte[] Pdf(string css, bool strict = true)
        => FactsPDF.Pdf.Write().WithPage(p => p.Size(300, 400).Margin(20)).WithStrict(strict).ToBytes($"<!doctype html><style>{css}</style>{Body}");

    private static FactsPdfException Fails(string css)
        => Assert.Throws<FactsPdfException>(() => Pdf(css))!;

    [TestCase("@container (min-width:1px){p{color:#c00}}")]
    [TestCase("@container (width >= 0px){.b{color:#c00;padding:9pt}}")]
    [TestCase("@container card (min-width:0){p{color:#c00}}", Description = "a named container")]
    [TestCase("@container not (max-width:1px){p{color:#c00}}", Description = "a negated query is unknown too")]
    [TestCase("@container (min-width:0) and (orientation:portrait){p{color:#c00}}")]
    [TestCase("@container (min-width:0) or (min-height:0){p{color:#c00}}")]
    [TestCase("@container (inline-size > 0px){p{color:#c00} @media print{.b{color:#00c}}}")]
    [TestCase("@media print{@container (min-width:0){p{color:#c00}}}", Description = "inside a matching @media block")]
    [TestCase("@container (min-width:0){@container (min-width:0){p{color:#c00}}}")]
    [TestCase(".a{@container (min-width:0){color:#c00} .b{@container (min-width:0){color:#c00}}}", Description = "nested in style rules")]
    public void ASizeQueryNeverApplies(string css)
        => Assert.That(Pdf("p{color:#080}" + css), Is.EqualTo(Pdf("p{color:#080}")));

    [Test]
    public void RulesAroundAContainerBlockStillApplyInOrder()
        => Assert.That(Pdf(".b{color:#00c} @container (min-width:0){.b{color:#c00}} p{font-size:14pt}"),
            Is.EqualTo(Pdf(".b{color:#00c} p{font-size:14pt}")));

    [TestCase("@container style(--theme: dark){p{color:#c00}}", Description = "a style query is evaluated against every element's parent")]
    [TestCase("@container (min-width:0) and style(--x){p{color:#c00}}")]
    [TestCase("@container scroll-state(stuck: top){p{color:#c00}}")]
    [TestCase("@container (min-width:0){@layer a{p{color:#c00}}}", Description = "a layer would be declared whatever the query")]
    [TestCase("@container (min-width:0){@keyframes k{from{color:red}}}")]
    public void QueriesAndContentsThatWouldNeedEvaluationFail(string css)
        => Assert.That(Fails(css).Code, Is.EqualTo("FPDF1204"));

    [TestCase("@container {p{color:#c00}}", Description = "no condition")]
    [TestCase("@container none (min-width:0){p{color:#c00}}", Description = "none is no container name")]
    [TestCase("@container (min-width:0) and (min-height:0) or (width:1px){p{color:#c00}}", Description = "and mixed with or")]
    [TestCase("@container card{p{color:#c00}}", Description = "a name without a condition")]
    public void AMalformedPreludeFailsWhenStrictAndIsDroppedOtherwise(string css)
    {
        Assert.That(Fails(css).Code, Is.EqualTo("FPDF1204"));
        Assert.That(Pdf(css, strict: false), Is.EqualTo(Pdf("")));
    }
}
