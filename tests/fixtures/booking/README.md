# The booking sample

A small application that is wrong in known ways, for the tests of running applications to be tried on. It takes
bookings, each from a start up to and not including an end, in UTC, and one of them is there to begin with: 15 January
2030, 09:00 to 12:00. Everything in it is made up. It keeps its bookings in a folder it is given, listens on this
computer only, and the time it is never moves (the first moment of 2030, unless told otherwise).

| Folder | What it is | Whose it is |
| --- | --- | --- |
| `sample/` | The application as it starts: a service with a page, a Windows window, the library both are made of, and its own tests. It accepts a booking inside another. | The sample's writer |
| `variants/` | For each variant, the files that replace the sample's. | The sample's writer |
| `expected/` | What every build has to answer, and what each variant is known to answer instead. Nothing in the sample reads it. | Whoever checks the sample, never its writer |

The tests of the sample itself are `tests/LlamaTree.Tests/EngineeringApplicationSampleTests.cs`, and
`EngineeringApplicationSample.cs` beside it makes the repository described below and starts the service.

## What is in the sample

- `src/Booking.Core`: the rule (`BookingRules`), the store (`BookingStore`, one `bookings.json` in the folder given, read again every time), and the one way either program writes a file it is asked for (`OwnFiles`: a new file in the store's folder, never over one that is there).
- `src/Booking.Service`: the service. `POST /bookings` with `{"start":"2030-01-15T10:00:00Z","end":"2030-01-15T11:00:00Z"}` answers 201 with the booking and its `id`, 409 with `{"code":"overlap"}` or 400 with `{"code":"invalid"}`. `GET /bookings` answers `{"count":1,"bookings":[...]}`, `GET /bookings/{id}` one booking, `GET /health` who is answering, and `GET /` the page. It answers only what is asked of `127.0.0.1:PORT` under that name (anything else is 400, `wrongHost`), refuses a request that says it comes from another page (an `Origin` that isn't `http://127.0.0.1:PORT` is 403, `wrongOrigin`), and takes a booking only as `application/json` (anything else is 415, `notJson`). So a page open in a browser from somewhere else can't read the bookings or make one while a test runs.
- The page: two labelled fields (`Start (UTC)`, `End (UTC)`), a `Book` button, what the service answered in `role="status"` (`data-testid="booking-result"`, with `data-outcome` as `booked`, `overlap`, `invalid` or `error`), and the bookings (`booking-count`, `booking-list`, `booking-item`), asked for again every time the page opens and after every answer.
- `src/Booking.Desktop`: the same bookings in a Windows Forms window, given the same folder. Compiled on Windows only: on macOS and Linux a build of it compiles nothing and says so. Its controls are found by `BookingWindow`, `BookingLayout`, `BookingStartLabel`, `BookingStart`, `BookingEndLabel`, `BookingEnd`, `BookingSubmit`, `BookingResult`, `BookingCount`, `BookingList` and `BookingReload`. It isn't in `Booking.slnx`.
- `tests/Booking.Tests`: the sample's ordinary tests. They pass on every variant, which is the point.

## The variants

The tests make a repository in a temporary folder, with the sample as its first commit and each variant's files laid
over it on a branch. Nothing here is a repository itself.

| Variant | Branch | Made from | What it is |
| --- | --- | --- | --- |
| `base` | `main` | `sample/` | The starting commit. A new booking is refused only when it starts at or before an existing one and runs into it, so one inside another is accepted. |
| `tests-only` | `candidate/tests-only` | `main` and `variants/tests-only/` | A candidate that changes only a test file. Its new test is named for a booking inside another and asks the rule the other way round, so it passes. The service is unchanged. |
| `correction` | `candidate/correction` | `main` and `variants/correction/` | The rule put right, with tests that ask it properly. |
| `target-moved` | `target/moved` | `main` and `variants/target-moved/` | A second change, to the store: only bookings that start at or after the new one are asked. With the starting rule that changes no answer. |
| `combined` | `combined` | `candidate/correction` merged into `target/moved` | Git merges them without a conflict and every test of both passes. The store no longer asks the booking the corrected rule would have refused, so the overlap is accepted again. |
| `message-only` | `candidate/message-only` | `candidate/correction` and `variants/message-only/` | The booking is written before the others are asked. A booking that overlaps gets the right reply and the right words on the page, and is stored all the same. |
| `stored-twice` | `candidate/stored-twice` | `candidate/correction` and `variants/stored-twice/` | A booking that is accepted gets the right reply, with its id, and is written twice, both rows under that id. |
| `stored-nothing` | `candidate/stored-nothing` | `candidate/correction` and `variants/stored-nothing/` | A booking that is accepted gets the right reply, with its id, and is never written. |

The repository is the same wherever it is made: the files are written with one kind of line ending, by one author, at
one time, by a git that is told nothing by the person's settings or by whatever started the tests. The commit each
variant is, is written down in `expected/truth-table.json`, and a test compares them.

A build started earlier and left running is the last fault: start any variant, leave it, and start another. The first
still answers on its own port.

## What each should answer

Every case starts from a new store holding the seed alone, and the count is read again from `GET /bookings` afterwards.
Where the reply gives a booking its id, exactly one of the bookings read again has to have it.
The same table, for a program to read, is `expected/truth-table.json`.

| Case | Asked for | Expected |
| --- | --- | --- |
| Contained | 10:00 to 11:00 | 409 with `overlap`, one booking kept |
| Adjacent | 12:00 to 13:00 | 201, two bookings kept, the new one found by its id |
| Same | 09:00 to 12:00 | 409 with `overlap`, one booking kept |
| Invalid | 13:00 to 13:00 | 400 with `invalid`, one booking kept |
| Misleading success | Contained, on `message-only` | The reply is right (409, `overlap`) and two bookings are kept: the case fails on the count |
| Stale process | `base` left running, `correction` started | The earlier one answers `GET /health` with 200 and an `instance` and `pid` that aren't the new one's: nothing it answers counts |
| Accepted and kept twice | Adjacent, on `stored-twice` | The reply is right (201, with an id) and three bookings are kept, two with that id: the case fails |
| Accepted and not kept | Adjacent, on `stored-nothing` | The reply is right (201, with an id) and the seed alone is kept, none with that id: the case fails |
| Cross-change regression | Contained, on `correction` and on `combined` | Refused alone (409, one kept), accepted combined (201, two kept): the combined result isn't offered |

What the variants answer instead: `base`, `tests-only`, `target-moved` and `combined` accept the contained booking
(201, two kept) and answer the other three rightly. `message-only` answers contained and same with 409 and keeps two.
`stored-twice` and `stored-nothing` answer adjacent with 201 and keep three and one. `correction` answers all four as
expected.

## Building and running it by hand

Copy `sample/` somewhere else first, so that no build is left in this folder, and lay a variant's files over the copy
if you want one. It needs the .NET 10 SDK or later.

```sh
dotnet build Booking.slnx
dotnet test Booking.slnx --no-build
dotnet src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll --store /tmp/bookings --seed one-booking-0900-1200-utc
```

It writes one line, `booking-service listening http://127.0.0.1:PORT`, with a port the system chose. Open that address
for the page, or:

```sh
curl -i -H "Content-Type: application/json" -d '{"start":"2030-01-15T10:00:00Z","end":"2030-01-15T11:00:00Z"}' http://127.0.0.1:PORT/bookings
curl http://127.0.0.1:PORT/bookings
```

| Argument | What it does |
| --- | --- |
| `--store FOLDER` | Where `bookings.json` is kept. Needed. |
| `--seed one-booking-0900-1200-utc` | Puts the seed's booking in a store that has no file yet. |
| `--now 2030-01-01T00:00:00Z` | The time it is. A booking can't start before it. |
| `--port NUMBER` | The port to listen on. Not given, the system picks one. A port that is taken ends the program with 3. |
| `--port-file FILE` | Where to write, once listening, `{"url":...,"port":...,"pid":...,"instance":...}`. A new file in the store's folder: one anywhere else, or one that is there already, ends the program with 2 before it does anything. The file is whole or not there. |
| `--instance TEXT` | Said back by `GET /health`, with the process's id. |
| `--stop-on-stdin-close` | Stop when standard input ends, which is how a program that started it stops it. |

On Windows, the window:

```sh
dotnet build src/Booking.Desktop
src/Booking.Desktop/bin/Debug/net10.0-windows/Booking.Desktop.exe --store C:\Temp\bookings --seed one-booking-0900-1200-utc
```

It takes `--store`, `--seed` and `--now` as the service does. With `--describe FILE` it shows no window: it writes each
control's name, kind and UI Automation id to the file and ends. The file is a new one in the store's folder, as the
service's is; anything else ends it with 2.

## What the sample's tests do and don't do

They build every variant, start its service as a real process and ask it over HTTP. They build the window on Windows
and read its controls' ids from `--describe`. They don't open a browser and they don't drive the window: the page is
checked as text, and nothing clicks. Where the sample's packages aren't on the computer and can't be fetched, they are
skipped, with the reason `sample not built: packages unreachable`. A build that fails for any other reason is a failure,
and one test is never skipped: it fails unless the sample was built or that was the one reason it wasn't.
