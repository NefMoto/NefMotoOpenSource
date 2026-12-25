# Status message sinks

Developer note for `StatusMessageType` and where each value goes in the GUI, the log file, and `ecuflash`.

## Types

| Type | Meaning |
| --- | --- |
| `ERROR` | Failures that must surface |
| `PROGRESS` | Long-op start, percent, outcome. A checksum-match skip on a diff read or diff write is `PROGRESS`, so the default CLI shows it. A tester-timeout idle is `Waiting Ns.` on one stderr line and in the status pane. The GUI bar uses that sample's percent. A five-baud address is `Address byte N%` on one stderr line until `Address byte sent.` The GUI bar uses the same percent, and the status pane does not list those ticks. The first address of a KWP1281 double wake is left off that line. |
| `USER` | Status-pane narrative |
| `LOG` | Diagnostic detail for the log file |
| `DEV` / `DEV_USER` | Debug-build detail |
| `TRACE` | Per-frame / protocol traffic |

## GUI (`ECUFlasher`)

| Type | Status pane | `NefMoto.log` |
| --- | --- | --- |
| `ERROR` | yes | yes |
| `PROGRESS` | yes | yes |
| `USER` | yes | yes |
| `LOG` | no | yes |
| `DEV` / `DEV_USER` | no | Debug builds only |
| `TRACE` | no | no (`Debug.Print` in Debug) |

## CLI (`ecuflash`)

| Type / helper | Stream | Default | `-v` | `-vv` | `-vvv` | `-d` |
| --- | --- | --- | --- | --- | --- | --- |
| `Result` (product lines) | stdout (or FILE only) | yes | yes | yes | yes | yes |
| `Error` / `ERROR` | stderr | yes | yes | yes | yes | yes |
| `Progress` / `PROGRESS` | stderr | yes | yes | yes | yes | yes |
| Prompts | stderr | yes | yes | yes | yes | yes |
| `Elapsed` | stderr | yes | yes | yes | yes | yes |
| `USER` | stderr | no | yes | yes | yes | (with `-v`) |
| `LOG` | stderr | no | no | yes | yes | (with `-vv`) |
| `DEV` / `DEV_USER` | stderr | no | no | no | yes | (with `-vvv`) |
| `TRACE` | stderr | no | no | no | no | yes |

With `-vv` or higher, `USER`, `LOG`, and `DEV` lines are prefixed with elapsed time from command start. With `-d`, `TRACE` lines use the same prefix. Progress, errors, prompts, and the final `Elapsed` line stay unprefixed.

`--help` / `-V` use stdout. Bad-arg usage uses stderr.
