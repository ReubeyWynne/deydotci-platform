using Deydotci.Web.Live;

namespace Deydotci.Web.Ui;

/// <summary>A clean server-rendered hidden input without Datastar signal binding.</summary>
internal sealed record HiddenField(string Name, string Value) : Widget
{
    protected override (bool Width, bool Height) Expands(RenderContext ctx) => (false, false);

    protected override void RenderCore(RenderContext ctx)
    {
        var el = ctx.Element("input", Key, (false, false)).Attr("type", "hidden").Attr("name", Name).Attr("value", Value);
        el.Open();
        el.Close();
    }
}

/// <summary>
/// A text input for confidential text. It has no signal, because a request can carry every signal of its page. Only the
/// form that holds the input sends its text. Every text input of Hyper needs a signal today, so remove this once one can go without.
/// </summary>
internal sealed record ConfidentialInput(string Name) : Widget
{
    protected override (bool Width, bool Height) Expands(RenderContext ctx) => (true, false);

    protected override void RenderCore(RenderContext ctx)
    {
        var el = ctx.Element("input", Key, (true, false)).Attr("type", "text").Attr("name", Name).Attr("required", "").Attr("autocomplete", "off").Attr("spellcheck", "false");
        el.Open();
        el.Close();
    }
}

/// <summary>
/// Progressive-enhancement forms: every form is valid native HTML (<c>method="post"</c> with exact names and
/// server-rendered hidden fields) so zero-JS and HTTP tests work as before. Enhanced browsers intercept submit
/// through Datastar (<c>@post(..., {contentType: 'form'})</c>) for in-place patches, inline errors, and toasts.
/// </summary>
internal static class Forms
{
    private static Signal<string> Bind(string key, string name) => new(Ident(key, name));

    private static string Ident(string key, string name) => new([.. (key + "_" + name).Where(char.IsAsciiLetterOrDigit)]);

    public static string ErrorId(string key) => "err-" + Ident(key, "form");

    /// <summary>A keyed inline error alert rendered inside a form when a Datastar submission is refused.</summary>
    public static Widget ErrorSlot(string errorKey, string? message = null) =>
        Container(key: errorKey, child: message is null ? null : Text(message))
            .Class("dc-form-error").Attr("role", "alert").Attr("aria-live", "polite");

    public static Widget Post(IRoute action, string label, IReadOnlyList<Widget?> children, string? formKey = null, bool enhance = true)
    {
        var errorKey = ErrorId(formKey ?? label);
        var form = Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 14, tag: SemanticTag.Form, children: [
            enhance ? ErrorSlot(errorKey) : null,
            enhance ? new HiddenField("_err", errorKey) : null,
            .. children,
        ]).Attr("method", "post").Attr("action", action.Url).Attr("aria-label", label);

        return enhance
            ? form.On("submit__prevent", Hyper.Widgets.Submit(action))
            : form;
    }

    /// <summary>A compact form of hidden fields and one button, laid out as a row so it fits inside a ledger row.</summary>
    public static Widget PostInline(IRoute action, string label, IReadOnlyList<Widget?> children, bool enhance = true)
    {
        var form = Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 6, tag: SemanticTag.Form, children: children)
            .Attr("method", "post").Attr("action", action.Url).Attr("aria-label", label);

        return enhance
            ? form.On("submit__prevent", Hyper.Widgets.Submit(action))
            : form;
    }

    /// <summary>A hidden field rendered as a plain <c>&lt;input type="hidden"&gt;</c> with no signal binding.</summary>
    public static Widget Hidden(string key, string name, string value) => new HiddenField(name, value);

    public static Widget Input(string key, string label, string name, string? value = null, bool required = true, InputType type = default, string? hint = null, string? placeholder = null)
    {
        var input = TextField(Bind(key, name), placeholder: placeholder, type: type, name: name, required: required);
        return Field(label, value is null ? input : input.Attr("value", value), hint, key: Ident(key, name));
    }

    /// <summary>A required field for confidential text. Use it in place of <see cref="Input"/>, which binds a signal.</summary>
    public static Widget Confidential(string key, string label, string name) =>
        Field(label, new ConfidentialInput(name).Class("ui-field").Attr("data-hw", "field"), key: Ident(key, name));

    public static Widget Choice(string key, string label, string name, IReadOnlyList<ChoiceOption> options, bool required = true) =>
        Field(label, Select(Bind(key, name), options, name, required: required), key: Ident(key, name));

    /// <summary>Every value of a closed list, in the order of its declaration.</summary>
    public static Widget Choice<T>(string key, string label, string name, IEnumerable<T> options) where T : struct, Enum =>
        Choice(key, label, name, [.. options.Select(option => new ChoiceOption(option.ToString(), Labels.Of(option)))]);

    public static Widget Units(string key, string label, string name, IEnumerable<UnitView> units) => Choice(key, label, name, Options(units));

    public static Widget Employers(string key, IEnumerable<EmployerView> employers) => Choice(key, "Employer", "employer", Options(employers));

    public static IReadOnlyList<ChoiceOption> Options(IEnumerable<UnitView> units) =>
        [.. units.Select(unit => new ChoiceOption(unit.Id, new string('·', unit.Depth * 2) + (unit.Depth > 0 ? " " : "") + unit.Name))];

    public static IReadOnlyList<ChoiceOption> Options(IEnumerable<EmployerView> employers) =>
        [.. employers.Select(employer => new ChoiceOption(employer.Id, employer.Name))];

    public static Widget Submit(string label, ButtonVariant variant = ButtonVariant.Primary) =>
        Row(mainAxisAlignment: MainAxisAlignment.End, children: [SubmitButton(label, variant)]).Class("dc-form-actions");

    /// <summary>
    /// The part that every accepted form adds to its patch: it closes the form's overlay and empties the form, makes a live
    /// list read again, and says <paramref name="message"/>.
    /// </summary>
    public static Patch Accepted(string message, Key? overlay = null) =>
        (overlay is { } form ? Patch.Run(Command.Close(form)) + Empty(form) : Patch.None) + LiveRegion.ReadAgain() + Shell.ToastPatch(message);

    /// <summary>A patch keeps what a person typed, so only a reset stops the next record from starting with the last one's values.</summary>
#pragma warning disable HW0004 // A key holds only letters, digits, hyphens and underscores.
    private static Patch Empty(Key overlay) => Patch.Script($"document.querySelector('[id=\"{overlay.Value}\"] form')?.reset()");
#pragma warning restore HW0004

    /// <summary>
    /// An ID that the form carries, so that a repeated submission finds the first one's work. It is in time order, which
    /// keeps inserts cheap for the database.
    /// </summary>
    public static string NewId() => Guid.CreateVersion7().ToString("N");
}
