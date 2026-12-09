# J. Simulator

J. Simulator is a Windows desktop application for studying and experimenting with queueing systems. It combines steady-state analytical calculations with an interactive discrete-event simulator, so you can inspect both theoretical performance and individual customer events.

The application targets .NET 8 and uses WPF for its interface.

## What it does

- Calculates queue performance for six model families:
  - **M/M/1** — exact, single server
  - **M/G/1** — exact Pollaczek–Khinchine result
  - **G/G/1** — improved G/G/1 approximation
  - **M/M/c** — exact Erlang-C result for parallel servers
  - **M/G/c** — M/M/c-based service-variability approximation
  - **G/G/c** — Allen–Cunneen approximation
- Reports utilization (`ρ`), offered load, idle proportion, `L`, `Lq`, `W`, `Wq`, response time, empty-system probability, and arrival/service SCVs where applicable.
- Stops analytical calculations for unstable configurations (`ρ ≥ 1`).
- Provides a live, step-by-step discrete-event simulation with FIFO, non-preemptive priority, and preemptive-priority disciplines.
- Simulates one or more parallel servers, shows the waiting queue and event history, and produces server and priority-class summaries.
- Visualizes runs with queue and timing charts, a queue-history plot, and an interactive server Gantt chart.
- Generates arrival and service times from exponential, Poisson, deterministic, uniform, normal, and gamma distributions. Poisson is available for arrivals only.
- Supports seeded runs, warm-up observations, scripted customers, manual queue additions/removals, and CSV export of simulation customers.
- Imports queue parameters from Excel (`.xls`/`.xlsx`) timestamp data and shares the imported profile across the calculator and simulator.
- Exports PDF reports containing inputs, formulas, results, interpretation notes, and charts.
- Stores display precision, time-unit labels, background choice, and a default report-export folder in the user’s AppData settings.

## Excel import format

The importer reads the first worksheet of an `.xls` or `.xlsx` workbook. It requires these headers (spacing, underscores, and casing are ignored):

| Required field | Meaning |
| --- | --- |
| `Date` | Operating date for the row |
| `Arrival_Time` | Customer arrival time |
| `Service_In` | Service start time |
| `Service_Out` | Service completion time |

At least three complete records are required. The importer estimates arrival and service rates and their sample variances in **minutes**. Interarrival intervals are calculated only within each operating day, so overnight closures do not distort the arrival process.

## Run the application

### Requirements

- Windows 10 or later
- .NET 8 SDK

### From a terminal

```powershell
dotnet restore .\JSimulator.sln
dotnet run --project .\JSimulator.App\JSimulator.App.csproj
```

You can also open `JSimulator.sln` in Visual Studio 2022 and run the `JSimulator.App` project.

## Run the verification suite

The repository includes a lightweight console-based verification project rather than a test-framework runner. It checks analytical formulas, stability validation, priority and multi-server event simulation, distribution sampling, stop rules, and Monte Carlo convergence.

```powershell
dotnet run --project .\JSimulator.Tests\JSimulator.Tests.csproj
```

## Project layout

```text
JSimulator.App/       WPF interface, view models, charts, Excel import, CSV/PDF export, and settings
JSimulator.Core/      Analytical models, discrete-event simulation, domain models, and PDF reporting
JSimulator.Tests/     Console-based verification suite
JSimulator.sln        Visual Studio solution
```

## Notes on the models

`M/M/1`, `M/G/1`, and `M/M/c` use exact steady-state formulas under their stated assumptions. `G/G/1`, `M/G/c`, and `G/G/c` are approximations; compare them with a sufficiently long simulation when variability or priority rules materially affect the system.

The calculator assumes a stable steady state. The simulator can still be used for a finite run with a heavily loaded or unstable configuration, but its metrics describe that finite observation window rather than a steady-state system.

## Main dependencies

- [OxyPlot.Wpf](https://github.com/oxyplot/oxyplot) for charts
- [ExcelDataReader](https://github.com/ExcelDataReader/ExcelDataReader) for `.xls` and `.xlsx` import
- [QuestPDF](https://www.questpdf.com/) for PDF reports
