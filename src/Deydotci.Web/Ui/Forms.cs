using Deydotci.Web.Live;

namespace Deydotci.Web.Ui;

/// <summary>
/// Progressive-enhancement forms: every form is valid native HTML (<c>method="post"</c> with exact names and
/// server-rendered hidden fields) so zero-JS and HTTP tests work as before. Enhanced browsers intercept submit
/// through Datastar (<c>@post(..., {contentType: 'form'})</c>) for in-place patches, inline errors, and toasts.
/// </summary>
internal static class Forms
{
    private static string Ident(string key, string name) => new([.. (key + "_" + name).Where(char.IsAsciiLetterOrDigit)]);

    public static string ErrorId(string key) => "err-" + Ident(key, "form");

    /// <summary>A keyed inline error alert rendered inside a form when a Datastar submission is refused.</summary>
    public static Widget ErrorSlot(string errorKey, string? message = null) =>
        Container(key: errorKey, child: message is null ? null : Text(message))
            .Class("dc-notice").Class(message is null ? "dc-form-error danger empty" : "dc-form-error danger").Attr("role", "alert").Attr("aria-live", "polite");

    public static Widget Post(IRoute action, string label, IReadOnlyList<Widget?> children, string? formKey = null, bool enhance = true)
    {
        var errorKey = ErrorId(formKey ?? label);
        var form = PostForm(action, [
            enhance ? ErrorSlot(errorKey) : null,
            enhance ? HiddenInput("_err", errorKey) : null,
            .. children,
        ], spacing: 14, key: formKey is null ? null : FormKey(formKey)).Attr("aria-label", label);

        return enhance ? form.Enhanced(action) : form;
    }

    /// <summary>A compact form of hidden fields and one button, laid out as a row so it fits inside a ledger row.</summary>
    public static Widget PostInline(IRoute action, string label, IReadOnlyList<Widget?> children, bool enhance = true)
    {
        var form = PostForm(action, [Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 6, children: children)])
            .Attr("aria-label", label);

        return Row(mainAxisSize: MainAxisSize.Min, children: [enhance ? form.Enhanced(action) : form]);
    }

    /// <summary>Sends the fields through Datastar, so that the answer can be a patch.</summary>
    private static Widget Enhanced(this Widget form, IRoute action) => form.On(Events.Submit, Hyper.Widgets.Submit(action), EventModifiers.Prevent);

    /// <summary>The element of the form in an overlay, or of any other form with a key of its own.</summary>
    private static Key FormKey(Key owner) => owner.Value + "-form-element";

    /// <summary>A number, date or time field. The type of its value picks the input.</summary>
    public static Widget Input<T>(string key, string label, string name, T? value, bool required = true, string? hint = null) where T : struct, IFormattable =>
        Field(label, InputField(name, value, required: required), hint, key: Ident(key, name));

    /// <summary>A text field. No field here binds a signal, because a request can carry every signal of its page.</summary>
    public static Widget Input(string key, string label, string name, string? value = null, bool required = true, string? hint = null) =>
        Field(label, TextField(name, value: value, required: required), hint, key: Ident(key, name));

    /// <summary>A required field for confidential text, which the browser neither remembers nor sends to a spelling service.</summary>
    public static Widget Confidential(string key, string label, string name) =>
        Field(label, TextField(name, autocomplete: "off", required: true).Attr("spellcheck", "false"), key: Ident(key, name));

    public static Widget Choice(string key, string label, string name, IReadOnlyList<ChoiceOption> options, bool required = true) =>
        Field(label, Select(name, options, required: required), key: Ident(key, name));

    /// <summary>Every value of a closed list, in the order of its declaration.</summary>
    public static Widget Choice<T>(string key, string label, string name, IEnumerable<T> options) where T : struct, Enum =>
        Choice(key, label, name, [.. options.Select(option => new ChoiceOption(option.ToString(), Labels.Of(option)))]);

    public static Widget Units(string key, string label, string name, IEnumerable<UnitView> units) => Choice(key, label, name, Options(units));

    public static Widget Employers(string key, IEnumerable<EmployerView> employers) => Choice(key, "Employer", "employer", Options(employers));

    public static IReadOnlyList<ChoiceOption> Options(IEnumerable<UnitView> units) =>
        [.. units.Select(unit => new ChoiceOption(unit.Id, new string('·', unit.Depth * 2) + (unit.Depth > 0 ? " " : "") + unit.Name))];

    public static IReadOnlyList<ChoiceOption> Options(IEnumerable<EmployerView> employers) =>
        [.. employers.Select(employer => new ChoiceOption(employer.Id, employer.Name))];

    /// <summary>
    /// Searches the whole list on the server while the person types or changes a filter. Without script, it is a form with a button.
    /// </summary>
    /// <param name="list">The list without a search. It answers with a patch of its results.</param>
    public static Widget Search(IRoute list, string label, string placeholder, string? value, params IReadOnlyList<Widget?> filters) =>
        Container(tag: SemanticTag.Form, child: Wrap(spacing: 8, runSpacing: 8, children: [
            SizedBox(width: Length.Clamp(160, Length.Vi(66), 320), child: TextField("q", InputType.Search, value, placeholder: placeholder)
                .Attr("aria-label", label)
                .On("input__debounce.200ms", Hyper.Widgets.Submit(list))),
            SubmitButton("Search", ButtonVariant.Outline),
            .. filters.Select(filter => filter is null ? null : SizedBox(width: 160, child: filter.On("change", Hyper.Widgets.Submit(list)))),
        ])).Attr("method", "get").Attr("action", list.Url).Attr("aria-label", label)
            .Enhanced(list);

    /// <summary>One value of a closed list, or all of them.</summary>
    public static Widget Filter<T>(string label, string name, string all, string? value) where T : struct, Enum =>
        Select(name, [new("", all), .. Enum.GetValues<T>().Select(option => new ChoiceOption(option.ToString(), Labels.Of(option)))], value ?? "")
            .Attr("aria-label", label);

    public static Widget Submit(string label, ButtonVariant variant = ButtonVariant.Primary) =>
        Row(mainAxisAlignment: MainAxisAlignment.End, children: [SubmitButton(label, variant)]);

    /// <summary>
    /// The part that every accepted form adds to its patch: it closes the form's overlay and empties the form, makes a live
    /// list read again, and says <paramref name="message"/>. A patch keeps what a person typed, so only the reset stops the
    /// next record from starting with the last one's values.
    /// </summary>
    public static Patch Accepted(string message, Key? overlay = null) =>
        (overlay is { } form ? Patch.Run(Command.Close(form)) + Patch.ResetForm(FormKey(form)) : Patch.None) + LiveRegion.ReadAgain() + Shell.ToastPatch(message);

    /// <summary>
    /// An ID that the form carries, so that a repeated submission finds the first one's work. It is in time order, which
    /// keeps inserts cheap for the database.
    /// </summary>
    public static string NewId() => Guid.CreateVersion7().ToString("N");
}
