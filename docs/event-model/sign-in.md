# Board: sign in, link providers and switch organisations

This board is the editable source for the third slice. It covers the third acceptance check of the onboarding milestone: bind a second provider to the same identity, meet the destination organisation's sign-in policy when switching, and revoke one membership while the other stays usable.

## Actors

- A **visitor** signs in through a provider that the host trusts.
- An **identity** holds one or more verified provider links and any number of memberships.
- An **organisation administrator** invites members, sets the sign-in policy and revokes memberships. They need authority over the root unit for the last two.
- A **provider** is an OpenID Connect issuer, such as a customer's Keycloak realm.

## Slices

| Slice | Kind | Command | Facts or records |
|---|---|---|---|
| `register-identity` | Control plane | `RegisterIdentity` | `IdentityAccount`, `ProviderBinding` |
| `link-provider` | Control plane | `LinkProvider` | `ProviderBinding` |
| `issue-invitation` | Control plane | `IssueInvitation` | `Invitation` |
| `claim-invitation` | Control plane | `ClaimInvitation` | `Invitation` (claimed), then the join of the first slice |
| `set-sign-in-policy` | Command | `SetSignInPolicy` | `SignInPolicyChanged` |
| `revoke-membership` | Command | `RevokeMembership` | `MembershipRevoked`, then `EndIdentityMembership` in the control plane |

## Examples

| Given | When | Then | Checked by |
|---|---|---|---|
| Nobody has used this provider account before | Sign in | Create nothing. Offer to create an account, and explain how to link an existing one. | `SignInTests` |
| Ada has accounts with the same email address at two providers | Sign in through each | Never link them automatically. | `SignInTests` |
| Ada is signed in through the first provider | Sign in at the second and confirm the link | Both sign-ins open the same identity. | `SignInTests` |
| A provider account already belongs to another identity | Try to link it | Reject the link and change nothing. | `SignInTests`, `ProviderBindingTests` |
| Acme accepts only the second provider | Open Acme after signing in through the first | Refuse every page and command of Acme, and offer the second provider. Other organisations stay open. | `SignInTests` |
| The same session | Sign in through the second provider | Open Acme. The session keeps both sign-ins, so switching back needs no new one. | `SignInTests` |
| Acme limits the age of a sign-in | Open Acme with an older sign-in, or one whose time the provider didn't state | Ask for a fresh sign-in. | `SignInPolicyTests` |
| An administrator's own session doesn't meet a new policy | Set the policy | Reject it, so that they can't lock themselves out. | `SignInPolicyTests`, `SignInTests` |
| An administrator of North only | Set the policy or revoke a membership | Reject the command, through the form or an internal message. | `SignInTests`, `MembershipRevocationTests` |
| An invitation is open | An identity accepts it | Join under that identity. The same identity can repeat it, and nobody else can use it. | `InvitationTests`, `SignInTests` |
| An invitation has expired, or its inviter has lost the authority to add members | Accept it | Reject it and start no membership. | `InvitationTests`, `SignInTests` |
| Ada belongs to Acme and Birch | Acme revokes her membership | Her session can't open Acme, and Birch still works. | `SignInTests` |

## Rules that the examples rely on

1. The issuer and the subject identify a provider account. The platform doesn't request, store or compare email addresses.
2. A link needs both proofs in one browser: a signed-in session, and a completed sign-in at the other provider. The person then confirms it with a form post.
3. The session cookie holds the identity ID and, for each provider used, the provider's key and the time of the sign-in. It holds no permissions and no personal data.
4. The policy is checked on every request to an organisation, from the organisation's own stream. A cookie can't outlive a policy change.
5. An invitation is a random secret. The control plane stores only its hash. The secret is shown once to the inviter.
6. The inviter is the actor of the join, so the tenant checks their authority when the invitation is accepted.
7. The tenant records a revocation first, and authorisation reads that. The control plane's link follows through a durable message, so a delay there only leaves the organisation's name on the home page.
