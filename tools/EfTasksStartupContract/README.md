# Check the EF Tasks startup selector

Use this [diagnostic](Program.cs) to reproduce the mismatch between the
startup property named in EF Tasks 10.0.12 diagnostics and the one its
MSBuild targets actually read. It checks parameter validation and renders
a command line. It never calls the task's `Execute` method, loads a startup
assembly, connects to a database or publishes native code.

## Run the probe

Use PowerShell 7 from the repository root with the [repository SDK](../../global.json).
The [project](EfTasksStartupContract.csproj) is outside [Conduit.slnx](../../Conduit.slnx).
It inherits [`net11.0`](../../Directory.Build.props) and loads the `net10.0`
task assembly from the [isolated EF 10.0.12 package set](../EfQueryPrecompilerRepro/Directory.Packages.props).
It supplies a .NET 10 target framework to the task. No `dotnet-ef` tool is
required.

Restore the project first. Ask MSBuild for the package directory so the
probe reads the same targets and package documentation even when the NuGet
cache is in a custom location.

```powershell
$project = 'tools/EfTasksStartupContract/EfTasksStartupContract.csproj'
dotnet restore $project
if ($LASTEXITCODE) { throw 'Could not restore the probe.' }

$package = dotnet msbuild $project -nologo -verbosity:quiet -getProperty:PkgMicrosoft_EntityFrameworkCore_Tasks
if ($LASTEXITCODE -or !$package) { throw 'Could not locate the restored EF Tasks package.' }

$evidence = Join-Path $PWD "artifacts/ef-tasks-startup/$([guid]::NewGuid().ToString('N'))"
dotnet run --project $project -c Release --no-restore -- $package $evidence
```

Expect exit 0 and **15 passing checks** in `result.txt`. The build may emit
`EF1001` warnings because the probe subclasses the internal `OperationTaskBase`.
Exit 2 means the argument count was wrong or the evidence path already
existed. Choose a new path for every attempt, including retries after a
failed check.

## Interpret the 10.0.12 result

Inspect `command.txt` without executing it. The probe writes empty JSON
objects for `Startup.deps.json` and `Startup.runtimeconfig.json`. It creates
no actual startup executable or DLL.

| Check | Expected behavior |
| --- | --- |
| Package targets | `OptimizeDbContext` receives `EFStartupAssembly` and `DbContextType`. The package's `docs/PACKAGE.md` and rejection message mention `EFStartupProject`. The imported props and targets have no mapping for it. |
| Startup selector | Lowercase `.exe` passes the suffix check. `.dll`, `.csproj` and `.EXE` fail. Omitting the selector passes validation. |
| Command construction | `--startup-assembly` points at `Startup.dll`. The command includes `--depsfile` and `--runtimeconfig` for the two sibling files. |

Passing this probe cannot establish support for a separate startup project
in MSBuild or successful query compilation. See
[the upstream documentation issue](https://github.com/dotnet/efcore/issues/39275)
for the property mismatch. For Conduit migrations use the
[design-time factory](../../Shared/ConduitLLM.Configuration/Data/ConfigurationDbContextFactory.cs)
and [EF tooling guide](../../scripts/migrations/README.md). For generated
query failures use the [query reproducer](../EfQueryPrecompilerRepro/README.md).
