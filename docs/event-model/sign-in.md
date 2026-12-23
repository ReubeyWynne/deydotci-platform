# Board: sign in, link providers and switch organisations

This board is the editable source for the third slice. It covers the third acceptance check of the onboarding milestone: bind a second provider to the same identity, meet the destination organisation's sign-in policy when switching, and revoke one membership while the other stays usable.

## Actors

- A **visitor** signs in at the identity host, through the provider that their work email address leads to.
- An **identity** holds one or more verified provider links and any number of memberships.
- An **organisation administrator** invites members, sets the sign-in policy and revokes memberships. They need authority over the root unit for the last two.
- A **provider** is an OpenID Connect issuer, such as a customer's Keycloak realm.

## Slices

| Slice | Kind | Command | Facts or records |
|---|---|---|---|
| `register-account` | Identity host | `POST /sign-in/register` | `Account`, `ProviderBinding` |
| `link-provider` | Identity host | `POST /sign-in/link` | `ProviderBinding` |
| `issue-invitation` | Control plane | `IssueInvitation` | `Invitation` |
| `claim-invitation` | Control plane | `ClaimInvitation` | `Invitation` (claimed) |
| `start-join` | Control plane | `StartJoin` | `JoiningSaga`, `MembershipJoin` (joining), `ReserveIdentity` |
| `reject-join` | Saga | `JoinStepRejected` for the awaited step | `MembershipJoin` (rejected), `IdentityMembership` (released) |
| `resume-join` | Saga | `ResumeJoin`, from the person's retry | The awaited step again |
| `set-sign-in-policy` | Command | `SetSignInPolicy` | `SignInPolicyChanged` |
| `revoke-membership` | Command | `RevokeMembership` | `MembershipRevoked`, then `EndIdentityMembership` in the control plane |

## Joining

Accepting an invitation claims it, then starts a `JoiningSaga` keyed by the membership ID. The person sees a progress page until the organisation opens. Each step travels on a durable local queue and is safe to repeat.

| Stage | Step message | Work | A rejection here |
|---|---|---|---|
| Accepted | `ReserveIdentity` | Reserve the identity's place in the control plane | Releases nothing, because this join holds nothing |
| IdentityReserved | `StartMembership` | Start the membership in the tenant, with the inviter as the actor | Releases this join's reservation |
| MembershipStarted | `LinkMember` | Confirm the reservation | Keeps the reservation, because the membership exists |
| IdentityLinked | `ConfirmMember` | Record `MembershipLinked` in the tenant | Keeps the reservation |

A transient failure is retried. When the retries run out, the join shows as stalled, keeps its reservation and offers a retry. The tenant answers `StartMembership` once. It stores a `MembershipDecision`, started or refused, in the same transaction as its own work. Every later or competing delivery reads that answer, so the reservation is released only after the refusal is final. A resume sends a step only when the join has stalled.

## Examples

| Given | When | Then | Checked by |
|---|---|---|---|
| A visitor opens the home page or the sign-in page | Look for providers | Name none. Ask for a work email address. | `SignInTests` |
| The domain of a work email address belongs to no provider | Continue | Say that no sign-in was found, and name none. | `SignInTests`, `ProviderSignInTests` |
| Mia signed in through Meridian | Provision Birch | Birch accepts only Meridian, and its policy form offers nothing else. | `SignInTests`, `ProvisioningTests` |
| Mia hasn't linked Harbour | Set Birch's policy to Harbour | Reject it with the same answer as for a provider that doesn't exist. | `SignInTests`, `SignInPolicyTests` |
| Birch accepts only Meridian | Open its invitation | Offer only Meridian. Somebody who joins with another sign-in links Meridian before Birch opens. | `SignInTests` |
| Nobody has used this provider account before | Sign in | Create nothing. Offer to create an account, and explain how to link an existing one. | `SignInTests` |
| Ada has accounts with the same email address at two providers | Sign in through each | Never link them automatically. | `SignInTests` |
| Ada is signed in through the first provider | Sign in at the second and confirm the link | Both sign-ins open the same identity. | `SignInTests` |
| Ada's session is older than ten minutes | Link a provider, through the link or a direct form post | Refuse it, and offer a sign-in through a provider that she has already linked. | `SignInPolicyTests`, `AccountRulesTests`, `WorkerDisclosureTests` |
| A provider account already belongs to another identity | Try to link it | Reject the link and change nothing. | `SignInTests`, `AccountRulesTests` |
| Acme accepts only the second provider | Open Acme after signing in through the first | Refuse every page and command of Acme, and offer the second provider. Other organisations stay open. | `SignInTests` |
| The same session | Sign in through the second provider | Open Acme. The session keeps both sign-ins, so switching back needs no new one. | `SignInTests` |
| Acme limits the age of a sign-in | Open Acme with an older sign-in, or one whose time the provider didn't state | Ask for a fresh sign-in. | `SignInPolicyTests` |
| An administrator's own session doesn't meet a new policy | Set the policy | Reject it, so that they can't lock themselves out. | `SignInPolicyTests`, `SignInTests` |
| An administrator of North only | Set the policy or revoke a membership | Reject the command, through the form or an internal message. | `SignInTests`, `MembershipRevocationTests` |
| An invitation is open | An identity accepts it | Join under that identity. The same identity can repeat it, and nobody else can use it. | `InvitationTests`, `SignInTests` |
| An invitation has expired, or its inviter has lost the authority to add members | Accept it | Reject it and start no membership. | `InvitationTests`, `SignInTests` |
| Ben joined Acme twice, and both memberships were revoked | Accept either old invitation, then a new one | Reject the old ones with HTTP 400. The new one works. | `SignInTests`, `IdentityMembershipTests` |
| The host stopped after the reservation | Start a new host | Finish the join. If the inviter has lost their authority since, reject it and release the reservation, so that a new invitation works. | `JoiningRecoveryTests` |
| The tenant committed the membership, but the reply was lost and the inviter lost their authority | The step runs again | Keep the membership and finish the join. | `JoiningRecoveryTests` |
| The tenant refused the membership, and the inviter has their authority again | The old `StartMembership` arrives late | Return the refusal and start no membership. | `JoiningRecoveryTests`, `MembershipRevocationTests` |
| Copies of one `StartMembership` run while the inviter loses their authority | They finish in any order | Every copy gets the same answer. | `JoiningRecoveryTests` |
| A step runs out of retries | Resume the join | Keep the reservation while it is stalled, then finish. | `JoiningRecoveryTests` |
| Ben has joined again | Late messages of the old join arrive | Change nothing. | `JoiningRecoveryTests`, `JoiningProgressTests` |
| Acme revoked Ben, and the control plane hasn't heard yet | Accept a new invitation | End the old link and join. | `JoiningRecoveryTests` |
| Ada belongs to Acme and Birch | Acme revokes her membership | Her session can't open Acme, and Birch still works. | `SignInTests` |

## Rules that the examples rely on

1. The issuer and the subject identify a provider account. The platform never compares accounts by email address. It asks a visitor for a work email address only to find the provider, and doesn't store it.
2. A link needs both proofs in one browser: a signed-in session whose own sign-in is at most ten minutes old, and a completed sign-in at the other provider. The person then confirms it with a form post. An older session signs in again first. Otherwise anyone at an unlocked browser could link their own account and use it to pass [step-up](disclose-details.md).
3. An access token holds the identity ID, the person's name, the linked providers and, for each provider used, the time of the sign-in. It holds no permission. The platform copies the name into its records when the person founds an organisation.
4. The policy is checked on every request to an organisation, from the organisation's own stream. A session can't outlive a policy change.
5. An invitation is a random secret. The control plane stores only its hash. The secret is shown once to the inviter.
6. The inviter is the actor of the join, so the tenant checks their authority when the membership starts.
7. The tenant records a revocation first, and authorisation reads that. The control plane's link follows through a durable message, so a delay there only leaves the organisation's name on the home page.
8. A membership ID can hold an identity's place only once. After a revocation or a rejected join, only a new membership ID can reserve it.
9. Only a definitive rejection before the membership exists releases a reservation, and it releases only its own. The refusal is durable in the tenant before the control plane hears of it.
