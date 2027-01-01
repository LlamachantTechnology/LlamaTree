# Native desktop checks

This optional adapter is for attended Windows checks of reviewed local programs. The Windows Desktop runtime for .NET 10 or a compatible later major version is required. The adapter uses the installed Windows UI Automation libraries. It has no NuGet package dependencies. Keep the helper and its supporting files together outside the candidate checkout. The normal application and tests do not load the UI Automation assemblies.

An unlocked, signed-in Windows session on WinSta0 is required. Each go holds the `desktop-session` resource and starts the reviewed executable suspended on a newly created non-input desktop. It joins a kill-on-close job before it runs. The input desktop is never switched. A fresh automation thread joins only the new desktop. It examines only the launched PID and start time, executable path and digest, and a single bound window. A second visible target window, changed focus outside the window, secure desktop, elevated process, missing pattern or ambiguous match stops the exercise. There is no screenshot, video, global keyboard or mouse input or clipboard support.

This isolates windows and temporary fixture data. **The process still runs as the current user.** Only use reviewed programs on a disposable workstation. The application session's normal restrictions on unattended launches still apply. Do not run the live tests on a PR worker or an elevated account.

## Install and check

From a reviewed checkout on Windows, with the SDK packs installed locally, set `$bin` to the absolute directory containing the published Windows LlamaTree executable. The following commands use an empty local restore source.

```powershell
$source = (New-Item -ItemType Directory -Force artifacts/desktop-local).FullName
dotnet restore tools/LlamaTree.Desktop --source $source -p:NuGetAudit=false
dotnet publish tools/LlamaTree.Desktop -c Release --no-restore -o "$bin/drivers/desktop"
& "$bin/LlamaTree.exe" --engineering-drivers
```

Enable Engineering Runs preview for the profile being checked. An installed result requires an actual fresh probe with UIA value, selection, invocation and visible readback on a separate fixture process. Use its reported build digest for driver `desktop` version 1. Require resource `desktop-session`, cleanup `closeWindow`, a trusted desktop profile with `stopProcess` and a direct executable under `{copy}/`. Approve the build and launch in the window. A browser or API scenario cannot supply this evidence. A missing, unsupported or unverified adapter blocks a required check.

Lookup uses one literal automation ID inside the bound window. WinForms labels can have a fixed accessibility name while the displayed count or outcome changes. For native static labels the helper reads the caption with a bounded `WM_GETTEXT` request after UI Automation locates the control. It checks visibility, the owning process and thread, and the parent window before and after reading. Use `setValue`, `invoke`, `select` by exact item name and `observe` with the values, visible and hidden expectations. For the booking fixture `reopen` invokes `BookingReload`, reopening the saved store in the same view. It never rebinds by title. The host compares each reading and separately confirms the job exited and its temporary folder was removed.

## Separate live lane

Use a **fresh, separate Windows test output directory** for this lane. Keep both optional helpers out of the ordinary test output and the clean-install package. The ordinary availability tests expect the drivers to be absent. A rebuild can leave an existing `drivers/` folder in place. Use a different directory for [live browser tests](../LlamaTree.Browser/README.md). The ordinary test project must already have been restored from approved local packages.

```powershell
$out = Join-Path $PWD 'artifacts/desktop-check'
if (Test-Path -LiteralPath $out) { throw 'Choose a new desktop validation folder.' }
dotnet build tests/LlamaTree.Tests --no-restore -p:DesktopValidation=true -o $out
if ($LASTEXITCODE) { throw 'Desktop validation build failed.' }
dotnet publish tools/LlamaTree.Desktop -c Release --no-restore -o "$out/drivers/desktop"
if ($LASTEXITCODE) { throw 'Desktop helper publish failed.' }
dotnet vstest "$out/LlamaTree.Tests.dll" --TestCaseFilter:"FullyQualifiedName~LiveDesktop_"
if ($LASTEXITCODE) { throw 'Live desktop checks failed.' }
```

Expect all live cases to be discovered and executed. Missing prerequisites are failures. The second booking window uses the same executable and title with a separate store. The test checks its unchanged control and store before and after interacting with the approved target. Both jobs must be empty. The other cases compare the corrected and misleading builds by their displayed result and persisted count.

## Observed coverage

On Windows x64, all four live checks passed with the separately published .NET Windows Desktop helper. The process and directory checks found no remaining fixture or helper processes or probe folders. The capability probe also reported unavailable without the helper. The Windows input-language indicator windows `UAC_InputIndicatorOverlayWnd` and `UAC Input Indicator` appeared on this machine. Neither is an automation target. Extra application windows are still refused. The tests did not lock or switch the operator's desktop.

No support is claimed for macOS Accessibility, Linux AT-SPI, WebView2 or inspecting a LlamaTree run in the installed application. The test lane exercises repository fixtures only.
