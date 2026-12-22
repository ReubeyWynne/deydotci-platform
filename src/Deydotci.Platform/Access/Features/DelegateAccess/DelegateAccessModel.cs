// Imported from an eventmodelers.ai board by `critterstack import-event-model`.
//
// This is ordinary C# and nothing regenerates it. The segmentation an import performs is a
// set of reported guesses, so a wrong guess is a one-line edit here rather than a re-import.

using System;
using System.Collections.Generic;
using JasperFx.Events.EventModeling;
using Deydotci.Platform.Access;

namespace Deydotci.Platform.Access.DelegateAccess;

public class DelegateAccessModel : EventModelDefinition
{
    public override void Configure(EventModelBuilder model)
    {
        model.InChapter("DelegateAccess");
        model.ForAggregate<MemberAccess>();

        // From chapter 'DelegateAccess', actor 'Administrator'.
        model.Command<GrantAccess>()
            .TriggeredBy("Members page", TriggerKind.Human)
            .Emits<AccessGranted>()
            .OnStream<MemberAccess>()
            .LinksToSpecification("GrantAccess/an administrator grants read access within their subtree", new SpecificationBody
            {
                GivenEvents =
                [
                    new GivenEventDescriptor("MembershipStarted") { Values = new Dictionary<string, string> { ["displayName"] = "Rob" } },
                ],
                Act = SpecificationActDescriptor.MessageReceived("GrantAccess", new Dictionary<string, string> { ["role"] = "Workforce reader", ["scope"] = "North" }),
                Outcomes =
                [
                    SpecificationOutcomeDescriptor.EventEmitted("AccessGranted", new Dictionary<string, string> { ["role"] = "Workforce reader", ["scope"] = "North" }),
                ],
            })
            .LinksToSpecification("GrantAccess/an administrator cannot grant access outside their subtree", new SpecificationBody
            {
                GivenEvents =
                [
                    new GivenEventDescriptor("MembershipStarted") { Values = new Dictionary<string, string> { ["displayName"] = "Rob" } },
                ],
                Act = SpecificationActDescriptor.MessageReceived("GrantAccess", new Dictionary<string, string> { ["role"] = "Workforce reader", ["scope"] = "South" }),
                Outcomes =
                [
                    SpecificationOutcomeDescriptor.Refusal("AccessDeniedException"),
                ],
            });

        // From chapter 'DelegateAccess', actor 'Administrator'.
        model.Command<RevokeAccess>()
            .TriggeredBy("Members page", TriggerKind.Human)
            .Emits<AccessRevoked>()
            .OnStream<MemberAccess>()
            .LinksToSpecification("RevokeAccess/an administrator revokes a grant within their subtree", new SpecificationBody
            {
                GivenEvents =
                [
                    new GivenEventDescriptor("MembershipStarted") { Values = new Dictionary<string, string> { ["displayName"] = "Rob" } },
                    new GivenEventDescriptor("AccessGranted") { Values = new Dictionary<string, string> { ["role"] = "Workforce reader", ["scope"] = "North" } },
                ],
                Act = SpecificationActDescriptor.MessageReceived("RevokeAccess"),
                Outcomes =
                [
                    SpecificationOutcomeDescriptor.EventEmitted("AccessRevoked"),
                ],
            });

        // From chapter 'DelegateAccess', actor 'Member'.
        model.View<MemberAccess>()
            .On<AccessGranted>()
            .On<AccessRevoked>();

        // The fields the board declares, so the model carries them before the code does (jasperfx#1299).
        // Once a type has members, what the code says wins; a field declared here that the code lacks is a hotspot.
        model.Shape<MemberAccess>()
            .Field("Id").OfType<Guid>().Identity();

        model.Shape<GrantAccess>()
            .Field("Id").OfType<Guid>().Identity()
            .Field("Role").OfType<string>()
            .Field("Scope").OfType<string>();

        model.Shape<RevokeAccess>()
            .Field("Id").OfType<Guid>().Identity();

        model.Shape<AccessGranted>()
            .Field("Role").OfType<string>()
            .Field("Scope").OfType<string>();
    }
}
