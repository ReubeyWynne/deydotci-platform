using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Protection;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Workforce;

/// <summary>The decisions about confidential details, checked without a database session.</summary>
public class DisclosureTests
{
    private const string Account = "GB00TEST1234";
    private static DateTimeOffset Now => SampleChart.Start.AddDays(1);

    private readonly SampleChart sample = new();
    private readonly WorkerRecord nell;
    private readonly ConfidentialDetails details;
    private static readonly SealedValue Encrypted = new(new("test", "wrapped"), [2]);

    public DisclosureTests()
    {
        nell = new(Guid.NewGuid(), "Nell", [In(sample.North)]);
        details = new(nell.Id, new() { [DetailCategory.BankAccount] = Encrypted });
    }

    private Place In(OrganisationUnitId unit, DateOnly? until = null) =>
        new(unit.Value, sample.Employer.Value, SampleChart.Start.ToDay(), until, until ?? DateOnly.MaxValue);

    private MemberAccess Member(Role role, OrganisationUnitId unit, DateTimeOffset? until = null)
    {
        var member = MemberAccess.Create(new MembershipStarted(MembershipId.New(), IdentityId.New(), "Ben", null, SampleChart.Start));
        return member.Apply(new AccessGranted(member.Membership, GrantId.New(), role.Id, AccessScope.Subtree(unit),
            new EffectivePeriod(SampleChart.Start, until), null, SampleChart.Start));
    }

    private static SessionAuthentication[] SignedIn(int minutesAgo) => [new("harbour", Now.AddMinutes(-minutesAgo))];

    private (Disclosure Answer, DisclosureRecord? Audit, SealedValue? ToOpen) Decide(MemberAccess actor, SessionAuthentication[] session, DetailCategory category = DetailCategory.BankAccount) =>
        Disclosures.Decide(new(sample.Organisation, actor.Membership, nell.Worker, DisclosureId.New(), category, DisclosurePurpose.Payroll, session),
            sample.Chart, actor, nell, details, Now);

    [Fact]
    public void ADisclosureRecordsWhoWhyAndWhichDetailButNotTheValue()
    {
        var ben = Member(RoleCatalogue.ConfidentialReader, sample.North);
        var (answer, audit, toOpen) = Decide(ben, SignedIn(1));
        Assert.Equal((DisclosureOutcome.Disclosed, Encrypted), (answer.Outcome, toOpen));
        Assert.Equal((ben.Id.Value, nell.Id, DetailCategory.BankAccount, DisclosurePurpose.Payroll, DisclosureOutcome.Disclosed),
            (audit!.ActorId, audit.WorkerId, audit.Category, audit.Purpose, audit.Outcome));
        Assert.Equal((ben.Grants[0].Id.Value, SignedIn(1)[0]), (audit.GrantId!.Value, audit.SignIn!.Value));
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
        foreach (var refused in new[] { expired, ended, reader, south }) Assert.Null(refused.ToOpen);
    }

    [Fact]
    public void AWorkersFormerUnitCanNoLongerRevealADetailAndTheAuditKeepsTheUnitsOfTheDay()
    {
        var session = SignedIn(1);
        Disclosure Attempt(MemberAccess actor, out DisclosureRecord? audit, params Place[] places)
        {
            var (answer, record, _) = Disclosures.Decide(new(sample.Organisation, actor.Membership, nell.Worker, DisclosureId.New(), DetailCategory.BankAccount, DisclosurePurpose.Payroll, session),
                sample.Chart, actor, nell with { Places = places }, details, Now);
            audit = record;
            return answer;
        }
        var north = Member(RoleCatalogue.ConfidentialReader, sample.North);
        var yesterday = Now.ToDay().AddDays(-1);

        Assert.Equal(DisclosureOutcome.WorkerNotFound, Attempt(north, out var audit, In(sample.North, yesterday), In(sample.South)).Outcome);
        Assert.Equal([sample.South.Value], audit!.UnitIds);
        // Two jobs at the same time: either unit is enough, and the auditors of both see the attempt.
        Assert.Equal(DisclosureOutcome.Disclosed, Attempt(north, out audit, In(sample.South), In(sample.North)).Outcome);
        Assert.Equal([sample.South.Value, sample.North.Value], audit!.UnitIds);
    }

    [Fact]
    public void ADetailThatIsNotRecordedIsAuditedAndAnUnknownWorkerOrChoiceIsNot()
    {
        var ben = Member(RoleCatalogue.ConfidentialReader, sample.North);
        var (answer, audit, toOpen) = Decide(ben, SignedIn(1), DetailCategory.NationalId);
        Assert.Equal((DisclosureOutcome.NothingRecorded, DisclosureOutcome.NothingRecorded), (answer.Outcome, audit!.Outcome));
        Assert.Null(toOpen);

        var command = new DiscloseWorkerDetail(sample.Organisation, ben.Membership, WorkerId.New(), DisclosureId.New(),
            DetailCategory.BankAccount, DisclosurePurpose.Payroll, SignedIn(1));
        var unknown = Disclosures.Decide(command, sample.Chart, ben, null, null, Now);
        Assert.Equal((DisclosureOutcome.WorkerNotFound, null), (unknown.Answer.Outcome, unknown.Audit));
        Assert.Throws<InvalidCommandException>(() => Disclosures.Decide(command with { Purpose = (DisclosurePurpose)99 }, sample.Chart, ben, nell, details, Now));
    }

    /// <summary>A key service that is down, so any use of it fails the test.</summary>
    private sealed class NoKeys : IKeyService
    {
        public Task<(byte[] Plain, WrappedKey Wrapped)> CreateDataKeyAsync(SealingContext context, CancellationToken cancellation) => throw new ProtectionException("Down");
        public Task<byte[]> UnwrapAsync(WrappedKey key, SealingContext context, CancellationToken cancellation) => throw new ProtectionException("Down");
    }

    [Fact]
    [Verifies(typeof(DiscloseWorkerDetailHandler), nameof(DiscloseWorkerDetailHandler.Handle))]
    public async Task ARefusalNeverAsksForAKeyAndAMissingKeyRevealsNothing()
    {
        Task<(Disclosure Answer, Wolverine.Marten.IMartenOp)> Handle(MemberAccess actor) => DiscloseWorkerDetailHandler.Handle(
            new(sample.Organisation, actor.Membership, nell.Worker, DisclosureId.New(), DetailCategory.BankAccount, DisclosurePurpose.Payroll, [new("harbour", DateTimeOffset.UtcNow.AddMinutes(-1))]),
            sample.Chart, actor, nell, details, new ValueProtector(new NoKeys()), TimeProvider.System, TestContext.Current.CancellationToken);
        var (answer, _) = await Handle(Member(RoleCatalogue.WorkforceReader, sample.North));
        Assert.Equal(DisclosureOutcome.AccessDenied, answer.Outcome);
        await Assert.ThrowsAsync<ProtectionException>(() => Handle(Member(RoleCatalogue.ConfidentialReader, sample.North)));
    }

    [Fact]
    public void AnEditorRecordsADetailWithinScopeAndKeepsTheOthers()
    {
        var editor = Member(RoleCatalogue.WorkforceEditor, sample.North);
        RecordWorkerDetail Record(string value) =>
            new(sample.Organisation, editor.Membership, nell.Worker, DetailCategory.HomeAddress, new Sensitive(value));
        Assert.Equal("1 High Street", ConfidentialDetails.Decide(Record(" 1 High Street "), sample.Chart, editor, nell, Now).Reveal());
        Assert.Equal([DetailCategory.HomeAddress, DetailCategory.BankAccount], details.With(DetailCategory.HomeAddress, Encrypted).Values.Keys.Order());

        foreach (var invalid in new[] { " ", "a\0b", new string('x', ConfidentialDetails.MaxLength + 1) })
            Assert.Throws<InvalidCommandException>(() => ConfidentialDetails.Decide(Record(invalid), sample.Chart, editor, nell, Now));
        var reader = Member(RoleCatalogue.ConfidentialReader, sample.North);
        var denied = Assert.Throws<AccessDeniedException>(() => ConfidentialDetails.Decide(Record("x"), sample.Chart, reader, nell, Now));
        var missing = Assert.Throws<AccessDeniedException>(() => ConfidentialDetails.Decide(Record("x"), sample.Chart, editor, null, Now));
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
