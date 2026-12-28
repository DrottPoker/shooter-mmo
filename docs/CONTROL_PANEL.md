# Control Panel

One local website that controls the game on this computer. This document owns
its start, pages, rules and trust boundary. What a page shows belongs to the
document of that area.

```powershell
./tools/ControlPanel.ps1
```

The command builds the panel, opens `http://127.0.0.1:5590/` and stays open.
`-Page Operations` or `-Page Benchmark` opens another page first and `-NoBrowser` only prints the
address. A second start opens the panel that already runs. Close it with
Ctrl+C. The game services and the monitoring stack then go on, and a benchmark
run stops.

| Page | What it is for |
| --- | --- |
| [Admin](#admin) | Every player, and what an administrator does to an account or a character |
| [Operations](#operations) | What runs on this computer, how the parts talk with each other, and starting and stopping them |
| [Benchmark](BENCHMARK.md#panel) | Saved benchmark runs and the buttons that start a new one |

## Admin

Needs the running game services, which the Operations page starts. The
[operator routes](SERVICE_FEATURES.md#operators) own what each action does.

**Players.** Search by username, character or whole email, or show only those in
the World or the banned. The list and the open player follow the game every five
seconds. Choose a player for the account with its history, and each character
with its level, gold, items, quests and orders.

**Account.** Ban for a time or until the ban is lifted, kick, and mute in chat.

**Character.** Give or take gold, give items or experience, and set the level. A
character in the World gets it within about ten seconds, and the order waits as
"Waiting" until then. A failed order says why.

Every action needs a reason, which the history keeps. Sending again after a lost
answer does not do it twice.

### Limits Of Admin

- All operators share one key, so the history does not name who acted.
- A banned player reads that the account is banned, without the reason or the end.
- There is no teleport, no quest tool and no announcement. The
  [Admin menu](SERVICE_FEATURES.md#development-admin-tools) of the client has the
  first two in Development.
- After two lost answers in a row for one order, the client may show the old level
  until its next change. The stored one is right.

## Operations

**System map.** Every part with its state and, on each connection, its traffic
over the last minute. A latency covers five minutes. Blue connections carry
traffic and red ones had failed calls. **Every connection** has all numbers as
a table.

**Processes.** The state comes from the services themselves, so it is right
also without the monitoring stack. DirectoryService, GameService and
SocialService answer `/health/ready`, and the Shard list says which Worlds are
online. A second process or a second Shard Group is listed only while it
answers.

**Dashboards.** The charts of the [Grafana dashboards](MONITORING.md#dashboards),
with their filters and a period. The panel reads the same files in
`observability/grafana/dashboards` and asks Prometheus and Loki through
Grafana, so both always show the same. Add or change a chart in those files
only. The panel draws the types `stat`, `timeseries`, `table` and `logs`, and
filters of the kind `label_values(<selector>, <label>)`. A test reads every
dashboard, so it fails when a file uses something else.

**Buttons.** They run the same commands as the command line, one at a time and
always to the end, and show the output:

| Button | Command |
| --- | --- |
| Start or stop the game services | `./tools/LocalStack.ps1 Start` or `Stop` |
| Restart one service | `./tools/LocalStack.ps1 Stop <service>`, then `Start <service>` |
| Start or stop monitoring | `docker compose -f docker-compose.observability.yml up -d --wait` or `down`. The stored metrics and logs stay. |

While a benchmark run measures, Admin and Operations read nothing and refuse
their buttons, so it never changes a result. A benchmark run does not start while a
command runs.

### Limits

- SocialService exports no telemetry. Its state and its calls to DirectoryService
  are shown, and its traffic with the players is not.
- The client exports no live telemetry. Its frame times and network numbers
  come from the client tasks of the [benchmark](BENCHMARK.md#client-tasks).
- The map leaves out requests for the Shard list, which the panel itself makes
  every five seconds. The dashboards count them.

## Trust Boundary

- The panel listens on `127.0.0.1` only and refuses requests under any other
  host name.
- Everything that changes something needs a key that is new for each start and
  that only the panel's own pages have. Pages cannot be shown inside another
  website.
- The browser sends the name of an action, never a command. The panel knows the
  commands.
- The panel adds the operator key to its own requests to the services. It reads the
  key from `.env`, and the browser never gets it.
- An open page loads itself again when the panel was started again.

The panel is a tool for the developer's computer. It is not part of a
deployment.

## Code

`tools/ControlPanel` holds the server and, in `web`, the pages. They have no
build step and use no library. `tools/Benchmark` owns the benchmark page and
its engine. The panel runs from a copy in `artifacts/control-panel`, so an open
panel never blocks a build. Start it again after a change.
