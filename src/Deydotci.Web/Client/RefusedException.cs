namespace Deydotci.Web.Client;

/// <summary>The API refused a request, or a form can't become one. <see cref="Ui.RefusalPages"/> shows it.</summary>
public sealed class RefusedException(Refusal refusal) : Exception(refusal.Detail)
{
    public RefusedException(string detail) : this(new Refusal(StatusCodes.Status400BadRequest, detail)) { }

    public Refusal Refusal => refusal;
}
