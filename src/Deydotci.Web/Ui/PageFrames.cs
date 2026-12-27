namespace Deydotci.Web.Ui;

/// <summary>A page of one organisation. The layout draws its organisation's bar and areas from what the page has already read.</summary>
public interface IOrganisationPage
{
    OrganisationContext Context { get; }

    /// <summary>The area that the navigation marks as current.</summary>
    Area Area { get; }
}

/// <summary>A page outside any organisation that has read who is signed in. The layout shows the account menu for them.</summary>
public interface IAccountPage
{
    string? SignedInAs { get; }
}
