using System;
using Deydotci.Platform.Attendance;
using Deydotci.Platform.Tenancy;
using Deydotci.Platform.Workforce;
using Xunit;

namespace Deydotci.Platform.Api;

/// <summary>
/// A contract's closed list and the domain's own have the same names, because the API converts between them by name.
/// </summary>
public class ViewTests
{
    [Theory, Verifies(typeof(Views))]
    [InlineData(typeof(Contracts.DetailKind), typeof(DetailCategory))]
    [InlineData(typeof(Contracts.DisclosureReason), typeof(DisclosurePurpose))]
    [InlineData(typeof(Contracts.DisclosureResult), typeof(DisclosureOutcome))]
    [InlineData(typeof(Contracts.WorkStatus), typeof(EmploymentStatus))]
    [InlineData(typeof(Contracts.ContractType), typeof(ContractKind))]
    [InlineData(typeof(Contracts.TimeState), typeof(TimeStatus))]
    [InlineData(typeof(Contracts.RepeatedTime), typeof(RepeatedHour))]
    [InlineData(typeof(Contracts.TimeCorrection), typeof(CorrectionReason))]
    [InlineData(typeof(Contracts.TimeVoiding), typeof(VoidReason))]
    [InlineData(typeof(Contracts.StorageKind), typeof(StorageChoice))]
    public void ContractsNameTheSameChoicesAsTheDomain(Type contract, Type domain) =>
        Assert.Equal(Enum.GetNames(domain), Enum.GetNames(contract));
}
