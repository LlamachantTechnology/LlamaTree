# Persist only aggregate counts. Raw runner messages, paths and attachments stay on the disposable worker.
param(
    [Parameter(Mandatory)][ValidateSet('api','github','javascript')][string]$Suite,
    [Parameter(Mandatory)][string]$Report,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
$counts = [ordered]@{ suite = $Suite; total = 0; passed = 0; failed = 0; skipped = 0; evidence = 'missing' }
try {
    if ($Suite -eq 'javascript') {
        $tap = [IO.File]::ReadAllText($Report)
        function Read-TapCount([string]$Label) {
            $lines = [regex]::Matches($tap, "(?m)^# $Label ([0-9]+)\r?$")
            if ($lines.Count -ne 1) { throw 'Incomplete TAP report' }
            return [int]$lines[0].Groups[1].Value
        }
        $counts.total = Read-TapCount 'tests'
        $counts.passed = Read-TapCount 'pass'
        $counts.failed = (Read-TapCount 'fail') + (Read-TapCount 'cancelled')
        $counts.skipped = (Read-TapCount 'skipped') + (Read-TapCount 'todo')
        $anchor = $true
    } else {
        $settings = New-Object System.Xml.XmlReaderSettings
        $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
        $settings.XmlResolver = $null
        $settings.MaxCharactersInDocument = 64000000
        $reader = [Xml.XmlReader]::Create($Report, $settings)
        try {
            $doc = New-Object Xml.XmlDocument
            $doc.XmlResolver = $null
            $doc.Load($reader)
        } finally { $reader.Dispose() }
        $tests = $doc.SelectNodes("/*[local-name()='TestRun']/*[local-name()='Results']/*[local-name()='UnitTestResult']")
        $summary = $doc.TestRun.ResultSummary
        $counts.total = [int]$summary.Counters.total
        $counts.passed = [int]$summary.Counters.passed
        $counts.failed = [int]$summary.Counters.failed
        $counts.skipped = $counts.total - $counts.passed - $counts.failed
        $required = if ($Suite -eq 'github') {
            'EngineeringWorkflowAcceptanceTests.Dirty_owner_duplicate_events_restarted_child_real_booking_moved_base_and_lost_deliveries'
        } else {
            'EngineeringApplicationHttpSampleTests.Given_to_a_session_the_driver_delivers_evidence_of_both_commits_that_the_judge_takes'
        }
        $anchor = $false
        $passes = 0
        foreach ($test in $tests) {
            if ($test.outcome -eq 'Passed') {
                $passes++
                if ($test.testName -ceq "LlamaTree.Tests.$required") { $anchor = $true }
            }
        }
        if ($summary.outcome -notin @('Completed', 'Failed') -or
            ($summary.outcome -eq 'Failed' -and $counts.failed -eq 0) -or
            $tests.Count -ne $counts.total -or $passes -ne $counts.passed) {
            throw 'Inconsistent TRX report'
        }
    }
    $counts.evidence = if ($counts.failed -gt 0) { 'failed' } else { 'incomplete' }
    if ($anchor -and $counts.passed -gt 0 -and $counts.total -eq $counts.passed -and
        $counts.failed -eq 0 -and $counts.skipped -eq 0) { $counts.evidence = 'passed' }
} catch { $counts.evidence = 'unreadable' }
$json = ConvertTo-Json -InputObject $counts -Compress
[IO.File]::WriteAllText($Output, $json, [Text.UTF8Encoding]::new($false))
Write-Output $json
if ($counts.evidence -ne 'passed') { exit 1 }
