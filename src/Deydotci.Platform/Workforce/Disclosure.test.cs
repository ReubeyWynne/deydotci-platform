using System;
using System.Text.Json;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Workforce;

/// <summary>The decisions about confidential details, checked without a database session.</summary>
public class DisclosureTests
{
    private const string Account = "GB00TEST1234";
    private static DateTimeOffset Now => SampleChart.Start.AddDays(1);

    private readonly SampleChart sample = new();
    private readonly WorkforceRecord nell;
    private readonly ConfidentialDetails details;

    public DisclosureTests()
    {
        nell = new(Guid.NewGuid(), sample.North.Value, "Nell", SampleChart.Start);
        details = new(nell.Id, new() { [DetailCategory.BankAccount] = Account });
    }

    private MemberAccess Member(Role role, OrganisationUnitId unit, DateTimeOffset? until = null)
    {
        var member = MemberAccess.Create(new MembershipStarted(MembershipId.New(), IdentityId.New(), "Ben", null, SampleChart.Start));
        return member.Apply(new AccessGranted(member.Membership, GrantId.New(), role.Id, AccessScope.Subtree(unit),
            new EffectivePeriod(SampleChart.Start, until), null, SampleChart.Start));
    }

    private static SessionAuthentication[] SignedIn(int minutesAgo) => [new("harbour", Now.AddMinutes(-minutesAgo))];

    private (Disclosure Answer, DisclosureRecord? Audit) Decide(MemberAccess actor, SessionAuthentication[] session, DetailCategory category = DetailCategory.BankAccount) =>
        Disclosures.Decide(new(sample.Organisation, actor.Membership, nell.Worker, DisclosureId.New(), category, DisclosurePurpose.Payroll, session),
            sample.Chart, actor, nell, details, Now);

    [Fact]
    public void ADisclosureRecordsWhoWhyAndWhichDetailButNotTheValue()
    {
        var ben = Member(RoleCatalogue.ConfidentialReader, sample.North);
        var (answer, audit) = Decide(ben, SignedIn(1));
        Assert.Equal((DisclosureOutcome.Disclosed, Account), (answer.Outcome, answer.Value!.Reveal()));
        Assert.Equal((ben.Id.Value, nell.Id, DetailCategory.BankAccount, DisclosurePurpose.Payroll, DisclosureOutcome.Disclosed),
            (audit!.ActorId, audit.WorkerId, audit.Category, audit.Purpose, audit.Outcome));
        Assert.Equal((ben.Grants[0].Id.Value, SignedIn(1)[0]), (audit.GrantId!.Value, audit.SignIn!.Value));
        Assert.DoesNotContain(Account, JsonSerializer.Serialize(audit));
        Assert.DoesNotContain(Account, answer.ToString());
    }

    [Fact]
    public void AnOldSignInAnEndedGrantAndAMissingPermissionAreRefusedAndRecorded()
    {
        var expired = Decide(Member(RoleCatalogue.ConfidentialReader, sample.North), SignedIn(11));
        Assert.Equal(StepUp.Window, expired.Answer.StepUp!.MaxAge);
        var ended = Decide(Member(RoleCatalogue.ConfidentialReader, sample.North, Now), SignedIn(1));
        var reader = Decide(Member(RoleCatalogue.WorkforceReader, sample.North), SignedIn(1));
        var south = Decide(Member(RoleCatalogue.ConfidentialReader, sample.South), SignedIn(1));

        Assert.Equal((DisclosureOutcome.StepUpRequired, DisclosureOutcome.StepUpRequired), (expired.Answer.Outcome, expired.Audit!.Outcome));
        Assert.Equal((DisclosureOutcome.AccessDenied, DisclosureOutcome.AccessDenied), (reader.Answer.Outcome, reader.Audit!.Outcome));
        // Someone who can't read the worker learns nothing, and the audit still names the refusal.
        foreach (var hidden in new[] { ended, south })
            Assert.Equal((DisclosureOutcome.WorkerNotFound, DisclosureOutcome.AccessDenied), (hidden.Answer.Outcome, hidden.Audit!.Outcome));
        foreach (var refused in new[] { expired, ended, reader, south }) Assert.Null(refused.Answer.Value);
    }

    [Fact]
    public void ADetailThatIsNotRecordedIsAuditedAndAnUnknownWorkerOrChoiceIsNot()
    {
        var ben = Member(RoleCatalogue.ConfidentialReader, sample.North);
        var (answer, audit) = Decide(ben, SignedIn(1), DetailCategory.NationalId);
        Assert.Equal((DisclosureOutcome.NothingRecorded, DisclosureOutcome.NothingRecorded), (answer.Outcome, audit!.Outcome));
        Assert.Null(answer.Value);

        var command = new DiscloseWorkerDetail(sample.Organisation, ben.Membership, WorkerId.New(), DisclosureId.New(),
            DetailCategory.BankAccount, DisclosurePurpose.Payroll, SignedIn(1));
        var unknown = Disclosures.Decide(command, sample.Chart, ben, null, null, Now);
        Assert.Equal((DisclosureOutcome.WorkerNotFound, null), (unknown.Answer.Outcome, unknown.Audit));
        Assert.Throws<InvalidCommandException>(() => Disclosures.Decide(command with { Purpose = (DisclosurePurpose)99 }, sample.Chart, ben, nell, details, Now));
    }

    [Fact]
    public void AnEditorRecordsADetailWithinScopeAndKeepsTheOthers()
    {
        var editor = Member(RoleCatalogue.WorkforceEditor, sample.North);
        RecordWorkerDetail Record(string value) =>
            new(sample.Organisation, editor.Membership, nell.Worker, DetailCategory.HomeAddress, new Sensitive(value));
        var changed = ConfidentialDetails.Decide(Record(" 1 High Street "), sample.Chart, editor, nell, details, Now)!;
        Assert.Equal(("1 High Street", Account), (changed.Values[DetailCategory.HomeAddress], changed.Values[DetailCategory.BankAccount]));
        Assert.Null(ConfidentialDetails.Decide(Record("1 High Street"), sample.Chart, editor, nell, changed, Now));

        foreach (var invalid in new[] { " ", "a\0b", new string('x', ConfidentialDetails.MaxLength + 1) })
            Assert.Throws<InvalidCommandException>(() => ConfidentialDetails.Decide(Record(invalid), sample.Chart, editor, nell, details, Now));
        var reader = Member(RoleCatalogue.ConfidentialReader, sample.North);
        var denied = Assert.Throws<AccessDeniedException>(() => ConfidentialDetails.Decide(Record("x"), sample.Chart, reader, nell, details, Now));
        var missing = Assert.Throws<AccessDeniedException>(() => ConfidentialDetails.Decide(Record("x"), sample.Chart, editor, null, null, Now));
        Assert.Equal(denied.Message, missing.Message);
    }

    [Fact]
    [Verifies(typeof(Sensitive)), Verifies(typeof(SensitiveJsonConverter))]
    public void ASensitiveValueNeverReachesTextOrJson()
    {
        var command = new RecordWorkerDetail(sample.Organisation, MembershipId.New(), nell.Worker, DetailCategory.BankAccount, new Sensitive(Account));
        Assert.DoesNotContain(Account, command.ToString());
        Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(command));
        Assert.Throws<NotSupportedException>(() => JsonSerializer.Deserialize<Sensitive>("\"x\""));
    }
}
