using System;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Workforce;

/// <summary>The registration decision, checked without a database session.</summary>
public class RegistrationTests
{
    private readonly SampleChart sample = new();
    private static DateTimeOffset Now => SampleChart.Start.AddDays(1);

    private MemberAccess Editor()
    {
        var member = MemberAccess.Create(new MembershipStarted(MembershipId.New(), IdentityId.New(), "Ed", null, SampleChart.Start));
        return member.Apply(new AccessGranted(member.Membership, GrantId.New(), RoleCatalogue.WorkforceEditor.Id,
            AccessScope.Subtree(sample.North), new EffectivePeriod(SampleChart.Start), null, SampleChart.Start));
    }

    [Fact]
    public void RegistersANewWorkerAndIgnoresAnIdenticalRetry()
    {
        var command = new RegisterWorker(sample.Organisation, Editor().Membership, WorkerId.New(), sample.NorthEast, " Ned ");
        var record = Registration.Decide(command, sample.Chart, Editor(), null, Now);
        Assert.Equal(new WorkforceRecord(command.Worker.Value, sample.NorthEast.Value, "Ned", Now), record);
        Assert.Null(Registration.Decide(command, sample.Chart, Editor(), record, Now));
    }

    [Fact]
    public void RejectsAConflictingRetryAndAUnitOutsideTheScope()
    {
        var command = new RegisterWorker(sample.Organisation, Editor().Membership, WorkerId.New(), sample.North, "Nell");
        var existing = Registration.Decide(command, sample.Chart, Editor(), null, Now);
        Assert.Throws<InvalidCommandException>(() =>
            Registration.Decide(command with { Name = "Nora" }, sample.Chart, Editor(), existing, Now));
        Assert.Throws<AccessDeniedException>(() =>
            Registration.Decide(command with { Unit = sample.South }, sample.Chart, Editor(), null, Now));
    }
}
