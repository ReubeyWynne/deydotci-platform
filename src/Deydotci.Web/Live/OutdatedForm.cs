using System.Text.Json.Serialization;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Live;

/// <summary>What a form on this page would offer if the server drew it now. It stays in the browser.</summary>
[SignalName("_offer")]
internal sealed class CurrentOffer : ClientSignals
{
    public string Fingerprint { get; set; } = "";
}

/// <summary>Native AOT needs the metadata of every group of signals that the pages send.</summary>
[JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web), JsonSerializable(typeof(CurrentOffer))]
internal sealed partial class LiveSignals : JsonSerializerContext;

/// <summary>
/// Appears above a form when its choices are out of date. No live patch touches a form, because someone may be filling it
/// in, so the stream only states the current offer and the browser compares it with <paramref name="Drawn"/>.
/// </summary>
internal sealed partial record OutdatedForm(string Drawn, string Message, IRoute Page) : Component
{
    private static readonly CurrentOffer Offer = new();

    public static OutdatedForm For(IEnumerable<ChoiceOption> options, string message, IRoute page) => new(Fingerprint.Of(options), message, page);

    /// <summary>Tells the open page what its form would offer now.</summary>
    public static LivePart Compare(IEnumerable<ChoiceOption> options) => new(Patch.Signals(new CurrentOffer { Fingerprint = Fingerprint.Of(options) }), 200);

    protected override Widget Build() =>
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 4, children: [
            Text(Message),
            Go(Page, "Reload the page"),
        ]).Class("dc-notice").Class("warning empty").AsStatus()
            .Signals(new CurrentOffer { Fingerprint = Drawn })
            .ClassWhen("empty", () => Offer.Fingerprint == Drawn);
}
