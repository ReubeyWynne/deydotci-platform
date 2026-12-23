# Board: keep time

This board is the editable source for attendance. It covers the time that a worker worked: who records it, who approves it, and what happens when it was wrong.

## Words

- An **entry** is one piece of worked time in one employment, from a start to an end, with the minutes of a break.
- An entry is **recorded** until someone approves it. It waits for approval in that state.
- An **approved** entry can be paid.
- A **correction** replaces the time of an entry. The entry is then recorded again and needs a new approval.
- A **voided** entry doesn't count, and it stays voided.
- A **revision** counts the facts of an entry. The first recording is revision 1.

## Actors

- A **timekeeper** holds `attendance.write` on a unit. They record, correct and void time there.
- An **approver** holds `attendance.approve` on a unit.
- A **reader** holds `attendance.read` on a unit and sees its time.

Two roles carry these permissions: Timekeeper and Time approver. Both can also read workers, because people record time from a worker's page. An administrator holds all three permissions. The workforce roles hold none, because hours are more than a list of workers needs.

## Slices

| Slice | Kind | Command or query | Facts or read model |
|---|---|---|---|
| `record-time` | Command | `RecordTime` | `TimeRecorded` |
| `correct-time` | Command | `CorrectTime` | `TimeCorrected` |
| `approve-time` | Command | `ApproveTime` | `TimeApproved` |
| `void-time` | Command | `VoidTime` | `TimeVoided` |
| `time-entry` | View | | `TimeEntry` |
| `read-time` | Query | `ListTime`, `GetTime` | `TimePage`, `TimeDetail` |

## Examples

| Given | When | Then | Checked by |
|---|---|---|---|
| Nell works in North | Record 22:00 to 06:00 with a 30-minute break | The entry has 7 h 30 min and belongs to the day on which the shift began. | `TimekeepingTests`, `BrowserJourneys` |
| The clocks go back during the shift | Record 22:00 to 06:00 | The entry has 9 hours. | `TimekeepingTests` |
| 01:30 came twice that night | Record an end at 01:30 | Refuse it until the timekeeper chooses the first or the second. | `TimekeepingTests` |
| Nell has an entry from 09:00 to 17:00 | Record 16:00 to 18:00 in the same employment | Reject it. In her other employment, accept it. | `TimekeepingTests`, `AttendanceTests` |
| Six overlapping entries are sent at the same time | Commit them | One commits. | `AttendanceTests` |
| Ann moved from North to South, and has left since | A North timekeeper corrects a day before the move | Accept it. The entry still names the assignment in North. | `TimekeepingTests`, `AttendanceTests` |
| The same North timekeeper | Correct that entry to a day after the move | Refuse it, because South decides about that day. | `TimekeepingTests`, `AttendanceTests` |
| An entry is approved | Send the same correction twice | One correction is stored. The new time counts once and waits for approval. | `TimekeepingTests`, `AttendanceTests` |
| Someone corrects an entry | An approver sends the approval of the page that they opened earlier | Refuse it, because they saw another time. | `TimekeepingTests` |
| An entry was recorded twice | Void it | Leave it in the list as voided, and take it out of the totals. | `AttendanceTests` |
| A member edits workers and holds no attendance role | Ask for the week | Show no time and no total. | `AttendanceTests` |

## Rules that the examples rely on

1. An entry holds two instants and the time zone in which someone read the clock. The day of an entry is the calendar day of its start in that zone.
2. An end that is earlier than the start is on the next day. An entry is therefore shorter than 24 hours, apart from a change of the clocks.
3. Nobody can record time that isn't over.
4. The assignment that covered the day decides the unit, and that unit decides who may act. Authority over the worker's unit of today isn't needed.
5. A correction needs authority over the unit of the old day and of the new day.
6. Every command after the first recording names the revision that the person saw. A repeated request changes nothing.
7. Entries of one employment never overlap. Entries of two employments can, because each employer keeps its own time.
8. Reasons come from closed lists, because free text could carry personal data into an event.
9. Someone who recorded time may approve it, when they hold both permissions. Every fact names the member who made it. A stricter rule would leave an organisation with one administrator unable to approve anything.
10. An entry can outlast a change of the last day of its employment. A timekeeper voids it when it wasn't worked.
