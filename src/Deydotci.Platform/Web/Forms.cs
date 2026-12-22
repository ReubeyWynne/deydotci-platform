using Hyper;
using static Hyper.Widgets;

namespace Deydotci.Platform.Web;

/// <summary>Native HTML forms that post and redirect, so that every page works without script.</summary>
internal static class Forms
{
    /// <summary>
    /// A signal name per field, because Hyper binds every input to a signal. The form key keeps the names unique
    /// and the same on every render.
    /// </summary>
    private static Signal<string> Bind(string key, string name) =>
        new(new string([.. (key + "_" + name).Where(char.IsAsciiLetterOrDigit)]));

    public static Widget Form(string action, IReadOnlyList<Widget?> children, string? label = null)
    {
        var form = Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 10, tag: SemanticTag.Form, children: children)
            .Attr("method", "post").Attr("action", action).Class("form");
        return label is null ? form : form.Attr("aria-label", label);
    }

    /// <summary>A form of hidden fields and one button, laid out as a row so that it can sit inside another row.</summary>
    public static Widget InlineForm(string action, IReadOnlyList<Widget?> children, string label) =>
        Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 6, tag: SemanticTag.Form, children: children)
            .Attr("method", "post").Attr("action", action).Attr("aria-label", label).Class("inline-form");

    /// <summary>A hidden field. The zero-sized box lets it sit in a row as well as in a column.</summary>
    public static Widget Hidden(string key, string name, string value) =>
        SizedBox(width: 0, height: 0, child: RawInput(Bind(key, name), name: name).Attr("value", value).Attr("hidden", "hidden"));

    public static Widget Field(string key, string label, string name, string? value = null, bool required = true, InputType type = default) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 4, children: [
            Text(label).Class("field-label"),
            value is null
                ? RawInput(Bind(key, name), type, name: name, required: required).Attr("aria-label", label).Class("input")
                : RawInput(Bind(key, name), type, name: name, required: required).Attr("value", value).Attr("aria-label", label).Class("input"),
        ]);

    public static Widget Choice(string key, string label, string name, IReadOnlyList<ChoiceOption> options, bool required = true) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 4, children: [
            Text(label).Class("field-label"),
            RawSelect(Bind(key, name), options, name: name, required: required).Attr("aria-label", label).Class("input"),
        ]);

    public static Widget Submit(string label, string kind = "primary") =>
        Row(mainAxisAlignment: MainAxisAlignment.End, children: [RawButton(Text(label), submit: true).Class("button " + kind)]);
}
