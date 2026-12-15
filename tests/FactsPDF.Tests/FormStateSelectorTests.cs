using NUnit.Framework;

namespace FactsPDF.Tests;

// The form-control state pseudo-classes read the states the markup sets (checked, disabled, readonly, a shown
// placeholder) and basic constraint validation (required, optional, valid, invalid, range); aggregate form or
// fieldset validation and interaction states still fail where they could match.
[TestFixture]
public sealed class FormStateSelectorTests
{
    private const string Form = """
        <!doctype html><html><body id="bd">
        <form id="f"><p id="p">
        <input id="t" value="v">
        <input id="ph" placeholder="hint">
        <input id="nl" placeholder="&#10;">
        <input id="ro" readonly>
        <input id="cb" type="checkbox" checked>
        <input id="cu" type="checkbox">
        <input id="rb" type="Radio" checked>
        <input id="sb" type="reset">
        <button id="bt" type="button">B</button>
        </p>
        <fieldset id="fs" disabled><p id="q"><input id="dt"><button id="db" type="button">D</button></p></fieldset>
        </form>
        <datalist id="dl"><optgroup id="og" disabled><option id="o1" selected>1</option></optgroup><option id="o2">2</option></datalist>
        </body></html>
        """;

    private static string Matched(string selector, string html = Form)
    {
        var ids = SelectorOracle.Matched(selector, html);
        return ids is null ? "INVALID" : string.Join(' ', ids);
    }

    [TestCase(":checked", "cb rb o1")]
    [TestCase("input:not(:checked)", "t ph nl ro cu sb dt")]
    [TestCase(":enabled", "t ph nl ro cb cu rb sb bt o2")]
    [TestCase(":disabled", "fs dt db og o1")]
    [TestCase(":read-write", "t ph nl")]
    [TestCase("input:read-only", "ro cb cu rb sb dt")]
    [TestCase(":placeholder-shown", "ph")]
    [TestCase("input:default, option:default", "cb rb o1")]
    [TestCase("input:in-range, input:out-of-range", "")]
    [TestCase("input:required", "")]
    [TestCase("input:optional", "t ph nl ro cb cu rb sb dt")]
    [TestCase("input:valid", "t ph nl cb cu rb")]
    [TestCase("input:invalid", "")]
    [TestCase("p:valid, p:required, p:indeterminate, p:default", "")]
    public void FormStatesMatchChrome(string selector, string expected)
        => Assert.That(Matched(selector), Is.EqualTo(expected), selector);

    [TestCase("form:invalid")]
    [TestCase("fieldset:valid")]
    [TestCase("input:indeterminate")]
    public void AggregateValidationAndInteractionStatesStillFail(string selector)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Matched(selector))!.Code, Is.EqualTo("FPDF1203"));

    [TestCase("<button id=a>S</button>")]
    [TestCase("<button id=a type=submit>S</button>")]
    [TestCase("<input id=a type=submit>")]
    public void DefaultOnASubmitButtonFails(string control)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Matched(":default", $"<p>{control}</p>"))!.Code, Is.EqualTo("FPDF1203"));
}
