namespace Deydotci.Web.Ui;

/// <summary>
/// The kit's controls inside native HTML forms that post and redirect, so that every page works without script. The kit's
/// own <c>Form</c> submits through Datastar.
/// </summary>
internal static class Forms
{
    /// <summary>
    /// A signal name per field, because Hyper binds every input to a signal. The form key keeps the names unique
    /// and the same on every render.
    /// </summary>
    private static Signal<string> Bind(string key, string name) => new(Ident(key, name));

    private static string Ident(string key, string name) => new([.. (key + "_" + name).Where(char.IsAsciiLetterOrDigit)]);

    public static Widget Post(IRoute action, string label, IReadOnlyList<Widget?> children) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 12, tag: SemanticTag.Form, children: children)
            .Attr("method", "post").Attr("action", action.Url).Attr("aria-label", label);

    /// <summary>A button that opens a form in a dialog, for a task that a page offers beside its content.</summary>
    public static Widget InDialog(string label, IRoute action, string key, IReadOnlyList<Widget?> children) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Start, children: [
            Button(label, variant: ButtonVariant.Outline, command: Command.ShowModal(key)),
            Dialog(key, label, Post(action, label, children)),
        ]);

    /// <summary>A form of hidden fields and one button, laid out as a row so that it can sit inside another row.</summary>
    public static Widget PostInline(IRoute action, string label, IReadOnlyList<Widget?> children) =>
        Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 6, tag: SemanticTag.Form, children: children)
            .Attr("method", "post").Attr("action", action.Url).Attr("aria-label", label);

    /// <summary>A hidden field. The zero-sized box lets it sit in a row as well as in a column.</summary>
    public static Widget Hidden(string key, string name, string value) =>
        SizedBox(width: 0, height: 0, child: RawInput(Bind(key, name), name: name).Attr("value", value).Attr("hidden", "hidden"));

    public static Widget Input(string key, string label, string name, string? value = null, bool required = true, InputType type = default, string? hint = null)
    {
        var input = TextField(Bind(key, name), type: type, name: name, required: required);
        return Field(label, value is null ? input : input.Attr("value", value), hint, key: Ident(key, name));
    }

    public static Widget Choice(string key, string label, string name, IReadOnlyList<ChoiceOption> options, bool required = true) =>
        Field(label, Select(Bind(key, name), options, name, required: required), key: Ident(key, name));

    /// <summary>Every value of a closed list, in the order of its declaration.</summary>
    public static Widget Choice<T>(string key, string label, string name, IEnumerable<T> options) where T : struct, Enum =>
        Choice(key, label, name, [.. options.Select(option => new ChoiceOption(option.ToString(), Labels.Of(option)))]);

    public static Widget Units(string key, string label, string name, IEnumerable<UnitView> units) =>
        Choice(key, label, name, [.. units.Select(unit => new ChoiceOption(unit.Id, new string('·', unit.Depth * 2) + (unit.Depth > 0 ? " " : "") + unit.Name))]);

    public static Widget Employers(string key, IEnumerable<EmployerView> employers) =>
        Choice(key, "Employer", "employer", [.. employers.Select(employer => new ChoiceOption(employer.Id, employer.Name))]);

    public static Widget Submit(string label) => Row(mainAxisAlignment: MainAxisAlignment.End, children: [SubmitButton(label)]);

    /// <summary>
    /// An ID that the form carries, so that a repeated submission finds the first one's work. It is in time order, which
    /// keeps inserts cheap for the database.
    /// </summary>
    public static string NewId() => Guid.CreateVersion7().ToString("N");
}
