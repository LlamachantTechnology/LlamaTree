# Optional browser driver

The desktop build and HTTP tests need neither Playwright nor Chromium. This helper is a separate framework-dependent executable. It pins Microsoft.Playwright 1.58.0 for .NET. That package ships Node driver 1.58.1. The helper checks both versions and the Chromium version specified by its pinned driver. See [NOTICE](NOTICE). Keep the component licenses in its publish folder. Chromium and its notices stay outside the repository.

## Provision on a trusted machine

1. Obtain the approved NuGet package and its dependencies from an operator-approved local source. Publish the helper separately with the .NET 10 SDK or later. Use the same OS and architecture as the installed desktop app. Keep the output together, including the hidden `.playwright` folder. Never provision from a candidate checkout.
2. Use the full Chromium build named by the pinned driver's `.playwright/package/browsers.json`. Keep the browser registry under `LlamaTree/Browsers` in the current account's .NET `LocalApplicationData` folder, outside every source checkout. On Windows this is `%LOCALAPPDATA%\LlamaTree\Browsers`. Provision the matching full browser archive into the registry layout expected by Playwright. An existing personal Chrome, a different revision, a headless shell alone or a disabled sandbox cannot be used. The app never installs or updates a browser.
3. Place the published helper under `drivers/browser` beside the installed LlamaTree executable. For a live test run, publish only into a **fresh, separate output directory** such as `artifacts/browser-validation`. Keep the ordinary test output, desktop lane and clean-install package free of the browser helper. The ordinary availability tests expect the optional drivers to be absent. Rebuilding in place can leave a previous `drivers/` folder there.
4. In a fresh, preview-enabled LlamaTree profile run `LlamaTree --engineering-drivers`. Require an installed browser line with the actual Chromium version and build digest. A probe starts a fresh sandboxed browser on a blank page, then closes it. An unavailable report blocks dispatch. Check the runtime, local registry, package version and OS sandbox dependencies. Do not disable the sandbox.
5. In the local catalog use a browser driver and browser profile, both at the reviewed versions. Set the driver's `build` to the reported digest, `version` to 1 and include `closeBrowserContext` in its cleanup duties. Changes to the helper or browser need a fresh probe, catalog review and approval. Keep the service build, launch and readiness settings under the service profile rules. No scenario chooses a binary.

After the ordinary test project has been restored and the booking fixture's packages have been cached, run the following commands from the root of a reviewed checkout. The Windows example uses an isolated test output. It does not install a browser.

```powershell
$bin = 'artifacts/browser-validation'
if (Test-Path -LiteralPath $bin) { throw 'Choose a new validation folder.' }
$env:RestoreSources = Join-Path $HOME '.nuget/packages'
$env:NuGetAudit = 'false'
$env:PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD = '1'
$env:GIT_ALLOW_PROTOCOL = 'file'
dotnet restore tools/LlamaTree.Browser --source $env:RestoreSources
if ($LASTEXITCODE) { throw 'Missing local Playwright package or dependency.' }
dotnet build tests/LlamaTree.Tests --no-restore -p:BrowserValidation=true -o $bin
if ($LASTEXITCODE) { throw 'Validation build failed.' }
dotnet publish tools/LlamaTree.Browser -c Release --no-restore -o "$bin/drivers/browser"
if ($LASTEXITCODE) { throw 'Helper publish failed.' }
dotnet vstest "$bin/LlamaTree.Tests.dll" --TestCaseFilter:FullyQualifiedName~EngineeringBrowserLiveTests --Logger:"trx;LogFileName=browser.trx" --ResultsDirectory:"$bin/TestResults"
if ($LASTEXITCODE) { throw 'Browser tests failed.' }
```

Use a Windows account whose local application data folder contains the registry. Some test wrappers redirect that folder and will correctly report the browser as unavailable. Require all 12 live cases including `Provisioned_Chromium_must_start_sandboxed_and_close` and `Green_suite_and_correct_banner_cannot_hide_a_second_persisted_row` in the TRX with no failures or skips. The ordinary test build has no live cases. Run the default package checks from a clean ordinary test output. The separate desktop-controls Chromium smoke does not validate this adapter.

## What a run does

Use **Multiple or withheld scenarios** in a trusted project. The executable example is in [EngineeringBrowserLiveTests.cs](../../tests/browser/EngineeringBrowserLiveTests.cs). Begin with `navigate` to a relative path. Use `fill` by label or test ID, `click` by role and name or test ID, `press` with an approved key, `reload` and `observe`. The host compares visible target counts from the browser with `visible` and `absent` expectations. To check a write, wait for its status and then assert the actual rows after reload. Never retry an ambiguous write in place. Start another approved go in a fresh fixture.

Each go has its own context, home and temporary files. Requests are restricted to the bound IPv4 loopback origin. Redirects, additional windows, socket upgrades, embedded frames and downloads are unsupported. Use a dedicated isolated machine for untrusted code. Browser request filtering does not isolate the build or service.

**Run once** keeps pictures off. The separate masked screenshot choice applies only to the current browser launch. On an assertion failure it can keep a private, masked layout PNG up to 2 MiB for the normal screenshot retention period of 14 days. Masking cannot guarantee that custom graphics or layout reveal nothing. Use disposable fixture data only. Trace video and raw browser recordings are disabled. Only assertion counts affect judgment.

Disable new launches in the project's application options. Stop active work and wait for cleanup before removing the optional helper from the installation. Keep history and reconcile quarantined resources before reuse. Browser results cannot satisfy desktop requirements.

## Validation status

On 31 December 2026 the Windows x64 run (build 26300) passed all 12 live cases with no skips using sandboxed Chromium 145.0.7632.6 (revision 1208). The booking service's misleading candidate passed its own suite and showed the expected message, but a reload exposed two rows. The corrected service passed both the rejection and adjacent booking checks. The run left no new browser, helper or service process and no new temporary profile or test folder. Browser execution on Linux and macOS remains unverified. This run provides no native desktop coverage.

The Microsoft.Playwright 1.58.0 NuGet archive from nuget.org occupied 199,754,007 bytes. The Windows framework-dependent helper publish contained 377 files totaling 103,600,216 bytes, including the Node runtime and notices. The separate Playwright registry provisioned from cdn.playwright.dev held Chromium (412,504,847 bytes), headless shell 1208 (270,257,465 bytes), ffmpeg 1011 (3,517,342 bytes) and winldd 1007 (258,560 bytes). The probe used the full Chromium executable. Use the digest printed for your own installation when approving a profile.
