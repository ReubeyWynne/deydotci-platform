# Board: employ workers

This board is the editable source for the workforce register. It replaces the placeholder records of milestone 0 with people, employers, employments and assignments.

## Words

- An **employer** is a legal entity of the organisation. It has no place in the chart of units, because one employer can staff several units.
- A **worker** is a person on the register. They need no account.
- An **employment** is one continuous engagement of a worker with one employer. A worker can have several at once, and can return after one ends.
- An **assignment** places the worker in one unit from a day. It lasts until the next assignment or the end of the employment.
- A **contract** holds the terms of an employment from a day: its kind and its weekly hours. It lasts until its own last day, the next contract or the end of the employment, whichever comes first.
- An **employee number** is how one employer knows a worker. The worker keeps it when they return to that employer.

## Actors

- An **administrator** of the whole organisation holds `organisation.manage` on the root unit and adds employers.
- An **editor** holds `workforce.write` on a unit. They register, move and end the workers there, agree their contracts and set their employee numbers.
- A **reader** holds `workforce.read` on a unit and sees its workers.

## Slices

| Slice | Kind | Command or query | Facts or read model |
|---|---|---|---|
| `add-employer` | Command | `AddEmployer` | `EmployerAdded`, on the chart's stream |
| `register-worker` | Command | `RegisterWorker` | `WorkerRegistered`, `EmploymentStarted`, `WorkerAssigned`, and the name in `WorkerRecord` |
| `start-employment` | Command | `StartEmployment` | `EmploymentStarted`, `WorkerAssigned` |
| `move-worker` | Command | `MoveWorker` | `WorkerAssigned` |
| `end-employment` | Command | `EndEmployment` | `EmploymentEnded` |
| `agree-contract` | Command | `AgreeContract` | `ContractAgreed` |
| `set-employee-number` | Command | `SetEmployeeNumber` | `Employee` |
| `employment-history` | View | | `EmploymentHistory` |
| `read-workforce` | Query | `ListWorkers`, `GetWorker`, `ExportWorkers` | `WorkerPage`, `WorkerDetail`, CSV |

## Examples

| Given | When | Then | Checked by |
|---|---|---|---|
| The organisation has no employer | Open the workforce page | Say what is missing instead of showing a form that can't work. | `WorkforceRegisterTests` |
| Acme employs Nell in North | Send the same registration again | Append nothing, and show one worker. | `EmploymentTests`, `WorkforceRegisterTests` |
| Nell works for Acme in North and for Acme Care in South | End her employment with Acme | Acme Care still employs her. North stops seeing her after her last day there. | `EmploymentTests`, `WorkforceRegisterTests` |
| Nell already works for Acme | Start another employment with Acme in the same period | Reject it. After her last day at Acme, a new employment is accepted. | `EmploymentTests`, `WorkforceRegisterTests` |
| Bo works in North | Move him to South from tomorrow | North sees him as current until the end of today. South sees him as not started. | `EmploymentTests`, `WorkforceRegisterTests` |
| Bo's move is planned for next week | End his employment before that | The move never happens. If the last day is corrected later, he stays in North. | `EmploymentTests` |
| Cat has left her only employment | A North reader opens the list | Show her as ended, so that someone can still correct her record. | `EmploymentTests`, `WorkforceRegisterTests` |
| Sol edits South only | Give a North worker a job in South | Refuse it. Otherwise Sol could reach that worker's confidential details. | `EmploymentTests` |
| Nora edits North only | End the worker's employment in South, or move a worker into South | Refuse both. | `EmploymentTests` |
| Dee left North and still works in South | Nora opens Dee's page or changes the old employment | Give the same answer as for a worker who doesn't exist. | `WorkforceRegisterTests` |
| Dee worked in North, then in South | A North confidential reader tries to reveal a detail | Answer "not found", and record the attempt for South's auditors. | `DisclosureTests` |
| Six overlapping employments with one employer start together | Commit them | One commits. The stored places still match a replay of the events. | `WorkforceRegisterTests` |
| Nell has a fixed-term contract until March | Agree a casual contract from today | The first contract ends yesterday, and the casual one applies from today. | `EmploymentTests`, `WorkforceRegisterTests` |
| Nell's fixed term runs out and nobody agrees another contract | Open her page | Show the contract as ended and the employment as current, so that an editor can act. | `EmploymentTests` |
| A contract is planned for next month | End the employment before that | The contract never applies. | `EmploymentTests` |
| Acme knows Ann as number 7 | Give Bo the same number at Acme, then at another employer | Reject the first and accept the second. | `WorkforceRegisterTests` |
| Two workers of one employer get one number at the same time | Commit both | One commits. | `WorkforceRegisterTests` |

## Rules that the examples rely on

1. Every fact holds the day from which it counts and the time when the platform learnt it. A backdated change is therefore visible as one. It also holds the member who made it.
2. No fact holds a name. `WorkerRecord` holds it, because that document can be corrected and erased.
3. First and last days are both included. Today is the calendar day in UTC until locations bring their own time zones.
4. A worker belongs to the units where they work now or later. Someone who has left every employment belongs to the unit of their last day.
5. A member sees a worker when they can read one of those units. They see only the assignments in units that they can read, and only the employments that have one.
6. A change to an employment needs authority over the worker and over a unit of that employment. A new unit needs authority too.
7. A confidential detail belongs to the person, so authority over any one of the worker's units is enough to record or reveal it.
8. A rejected overlap tells an editor that the worker has another employment with that employer, even when it is outside the editor's scope.
9. A fixed term needs a last day, and no other kind has one. The end of a fixed term doesn't end the employment. Only `EndEmployment` does.
10. Contracts and the employee number belong to the whole employment, so every member who can see the employment sees them.
11. Pay isn't part of a contract here. It needs the protection of a confidential detail, and an event can't be changed.
12. An employee number identifies a person, so no event holds it.
