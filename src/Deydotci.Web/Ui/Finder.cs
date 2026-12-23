namespace Deydotci.Web.Ui;

/// <summary>
/// A search in an overlay whose results come from the server. It is a form around its dialog and, if it has one, the button
/// that opens it. Requests therefore carry only the search text, and never what someone typed elsewhere on the page.
/// Enter submits the form, and the server answers with the page of the best match.
/// </summary>
internal static class Finder
{
    /// <param name="trigger">Opens the finder and loads the results for the text that it holds.</param>
    public static Widget Of(Key key, string title, string placeholder, IRoute search, Widget results, Widget? trigger = null)
    {
        var input = TextField(new Signal<string>("_" + key.Value.Replace('-', '_')), type: InputType.Search, placeholder: placeholder, name: "q")
            .Attr("data-search-input", "").Attr("role", "combobox").Attr("aria-autocomplete", "list")
            .Attr("aria-controls", key.Value + "-options").Attr("aria-expanded", "true").Attr("aria-label", title).Attr("autocomplete", "off")
            .On("input__debounce.150ms", Submit(search));
        return Column(tag: SemanticTag.Form, children: [
            trigger is null ? null : Button(trigger, onPressed: Submit(search), variant: ButtonVariant.Ghost, command: Command.ShowModal(key)).Class($"dc-bar-button {key.Value}-trigger"),
            Dialog(key, title, Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 8, children: [input, results]).Class("dc-finder-body"))
                .Class("ui-palette dc-finder").Attr("data-search-dialog", ""),
        ]).Class("dc-finder-form").Attr("method", "get").Attr("action", search.Url).Attr("aria-label", title);
    }
}
