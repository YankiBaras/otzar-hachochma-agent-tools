# IT-780: live end-to-end test through the MCP protocol. Needs Responsa installed (and its disk connected).
# Starts dist\responsa-mcp.exe, sends JSON-RPC lines on stdin, prints the replies (shortened).
param([int]$Width = 700)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $here '..\dist\responsa-mcp.exe'
$calls = @(
  @{ jsonrpc = '2.0'; id = 1; method = 'initialize'; params = @{ protocolVersion = '2024-11-05'; capabilities = @{}; clientInfo = @{ name = 'live-test'; version = '1' } } },
  @{ jsonrpc = '2.0'; method = 'notifications/initialized' },
  @{ jsonrpc = '2.0'; id = 2; method = 'tools/list' },
  @{ jsonrpc = '2.0'; id = 3; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = '#מקוה [1:3] #טהרה'; all_databases = $true; limit = 3 } } },
  @{ jsonrpc = '2.0'; id = 4; method = 'tools/call'; params = @{ name = 'get_results'; arguments = @{ search_id = '@3'; from = 101; count = 2 } } },
  # IT-793: after saves of 1-3 and 101-102, earlier marks must not leak into later ranges
  @{ jsonrpc = '2.0'; id = 41; method = 'tools/call'; params = @{ name = 'get_results'; arguments = @{ search_id = '@3'; from = 2; count = 2 } }; same = @(3, 2) },
  @{ jsonrpc = '2.0'; id = 42; method = 'tools/call'; params = @{ name = 'get_results'; arguments = @{ search_id = '@3'; from = 3; count = 1 } }; same = @(3, 3) },
  @{ jsonrpc = '2.0'; id = 43; method = 'tools/call'; params = @{ name = 'get_results'; arguments = @{ search_id = '@3'; from = 102; count = 1 } }; same = @(4, 102) },
  @{ jsonrpc = '2.0'; id = 44; method = 'tools/call'; params = @{ name = 'get_results'; arguments = @{ search_id = '@3'; from = 1432; count = 5 } } },
  @{ jsonrpc = '2.0'; id = 45; method = 'tools/call'; params = @{ name = 'get_results'; arguments = @{ search_id = '@3'; from = 51; count = 50 } } },
  @{ jsonrpc = '2.0'; id = 46; method = 'tools/call'; params = @{ name = 'get_results'; arguments = @{ search_id = '@3'; from = 1; count = 3 } }; same = @(3, 1) },
  @{ jsonrpc = '2.0'; id = 5; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = 'נר [3:1] שבת' } } },
  @{ jsonrpc = '2.0'; id = 6; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = 'שטר' ; all_databases = $true } } },
  @{ jsonrpc = '2.0'; id = 7; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = 'קקקזזזפפפ'; all_databases = $true } } },
  @{ jsonrpc = '2.0'; id = 8; method = 'tools/call'; params = @{ name = 'open_text'; arguments = @{ reference = 'שוע אוח רסג'; max_chars = 800 } } },
  @{ jsonrpc = '2.0'; id = 9; method = 'tools/call'; params = @{ name = 'open_text'; arguments = @{ reference = 'שבת ד ב'; max_chars = 500 } } },
  @{ jsonrpc = '2.0'; id = 10; method = 'tools/call'; params = @{ name = 'open_text'; arguments = @{ reference = 'בבלי ברכות סה א' } } },
  # IT-933: the same text page by page to its end (max_chars 5500: over the text's 5,184 chars, under the 62 lines x 92
  # = 5,704 estimated, so not one "all"), then with max_chars 7000, which covers it: one "all" save, decided before any
  # save (review round 1: paged it counted 17,019, "all" 12,283). The joined pages must be the same text.
  @{ jsonrpc = '2.0'; id = 101; method = 'tools/call'; params = @{ name = 'open_text'; arguments = @{ reference = 'שוע אוח רסג'; max_chars = 5500 } } },
  @{ jsonrpc = '2.0'; id = 102; method = 'tools/call'; params = @{ name = 'open_text'; arguments = @{ reference = 'שוע אוח רסג'; max_chars = 7000 } } },
  @{ jsonrpc = '2.0'; id = 11; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = 'x'; limit = 99 } } },
  @{ jsonrpc = '2.0'; id = 12; method = 'tools/call'; params = @{ name = 'status'; arguments = @{} } },
  @{ jsonrpc = '2.0'; id = 13; method = 'tools/call'; params = @{ name = 'close_windows'; arguments = @{} } },
  # IT-789: books scope. Expect: Daniel only, 3 results incl. 11:41; then an unscoped search restarts the instance
  # (note) and searches all databases again; ambiguous / unknown names are errors with candidates; a commentator path.
  @{ jsonrpc = '2.0'; id = 14; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = '#(אדום/עשו)'; books = @('דניאל'); limit = 5 } }; scope = @('תנ"ך / דניאל') },
  @{ jsonrpc = '2.0'; id = 140; method = 'tools/call'; params = @{ name = 'get_results'; arguments = @{ search_id = '@14'; from = 3; count = 1 } }; same = @(14, 3) },
  @{ jsonrpc = '2.0'; id = 141; method = 'tools/call'; params = @{ name = 'open_text'; arguments = @{ reference = 'בבלי ברכות ב א'; max_chars = 500 } } },
  # IT-892: without books right after the Daniel scope: every database (no restart, no "מוגבל לספרים"), and the
  # Daniel search_id still works. In Daniel alone this query finds nothing (measured on 29: 0, "מוגבל לספרים").
  @{ jsonrpc = '2.0'; id = 142; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = 'שבת חנוכה'; limit = 2 } }; widened = $true },
  @{ jsonrpc = '2.0'; id = 143; method = 'tools/call'; params = @{ name = 'get_results'; arguments = @{ search_id = '@14'; from = 3; count = 1 } }; same = @(14, 3) },
  @{ jsonrpc = '2.0'; id = 15; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = '#מקוה [1:3] #טהרה'; all_databases = $false; limit = 1 } } },
  @{ jsonrpc = '2.0'; id = 16; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = '#(אדום/עשו)'; books = @('רש"י') } } },
  @{ jsonrpc = '2.0'; id = 17; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = '#(אדום/עשו)'; books = @('ספר שאינו קיים') } } },
  @{ jsonrpc = '2.0'; id = 18; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = '#(אדום/עשו)'; books = @('דניאל'); all_databases = $true } } },
  @{ jsonrpc = '2.0'; id = 19; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = '#מלך'; books = @('רש"י ומפרשיו / רש"י / דניאל', 'מצודת דוד', 'אסתר'); limit = 2 } }; scope = @('תנ"ך / אסתר', 'מפרשי תנ"ך / רש"י ומפרשיו / רש"י / דניאל', 'מפרשי תנ"ך / מפרשי תנ"ך / מצודת דוד') },
  @{ jsonrpc = '2.0'; id = 20; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = '#מקוה [1:3] #טהרה'; all_databases = $true; limit = 1 } } },
  @{ jsonrpc = '2.0'; id = 21; method = 'tools/call'; params = @{ name = 'search'; arguments = @{ query = '#מקוה [1:3] #טהרה'; limit = 1 } } }
)
# IT-933: Responsa's weekly text-save counter, READ ONLY (Report= in Responsa.ini). Today's entry, before and after each call.
$ini = Get-ChildItem "$env:PUBLIC\Documents" -Directory -Filter 'Responsa*' -EA SilentlyContinue | ForEach-Object { Join-Path $_.FullName 'Responsa.ini' } | Where-Object { Test-Path $_ } | Sort-Object { (Get-Item $_).LastWriteTime } | Select-Object -Last 1
function Today-Count {
  if (-not $ini) { return -1 }
  $fs = [IO.FileStream]::new($ini, 'Open', 'Read', 'ReadWrite, Delete')
  try { $t = ([IO.StreamReader]::new($fs, [Text.Encoding]::Default, $true)).ReadToEnd() } finally { $fs.Dispose() }
  $m = [regex]::Match($t, '(?m)^Report=(.*)$'); if (-not $m.Success) { return 0 }
  $day = (Get-Date).ToString('ddMMyy'); $sum = 0
  foreach ($e in $m.Groups[1].Value.Trim().Split(',')) { $e = $e.Trim(); if ($e.StartsWith($day) -and $e.Length -gt 6) { $sum += [long]$e.Substring(6) } }
  return $sum
}
"Responsa.ini: $ini; counted today before the test: $(Today-Count)"
$psi = New-Object Diagnostics.ProcessStartInfo $exe
$psi.UseShellExecute = $false; $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
$psi.StandardOutputEncoding = [Text.Encoding]::UTF8
$p = [Diagnostics.Process]::Start($psi)
$in = New-Object IO.StreamWriter($p.StandardInput.BaseStream, (New-Object Text.UTF8Encoding $false)); $in.AutoFlush = $true
$replies = @{}; $ok = 0; $bad = 0
function Assert($cond, $what) {
  if ($cond) { $script:ok++; "    PASS $what" } else { $script:bad++; "    FAIL $what" }
}
foreach ($c in $calls) {
  $same = $c.same; $c.Remove('same')
  $scope = $c.scope; $c.Remove('scope')   # IT-794: a books search must succeed with exactly this read-back
  $widened = $c.widened; $c.Remove('widened')   # IT-892: a search without books after a books scope
  $sid = if ($c.params.arguments) { $c.params.arguments.search_id } else { $null }
  if ($sid -is [string] -and $sid.StartsWith('@')) {
    $from = [int]$sid.Substring(1)
    $c.params.arguments.search_id = if ($replies[$from]) { $replies[$from].search_id } else { -1 }
  }
  $line = $c | ConvertTo-Json -Depth 10 -Compress
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $count0 = Today-Count
  $in.WriteLine($line)
  if (-not $c.ContainsKey('id')) { continue }
  $resp = $p.StandardOutput.ReadLine()
  $label = if ($c.params.name) { "$($c.params.name) $($c.params.arguments | ConvertTo-Json -Compress)" } else { $c.method }
  $short = if ($resp.Length -gt $Width) { $resp.Substring(0, $Width) + '...' } else { $resp }
  "[{0}] {1} ({2:N1}s)`n    {3}" -f $c.id, $label, $sw.Elapsed.TotalSeconds, $short
  $name = $c.params.name
  $count1 = Today-Count; $added = $count1 - $count0
  if ($name) { "    Report= today: $count0 -> $count1 (+$added)" }
  # IT-933: searches and results saves are not counted (pilot's finding, checked here on 29)
  if ($name -eq 'search' -or $name -eq 'get_results') { Assert ($added -eq 0) "[$($c.id)] $name added nothing to Report= (+$added)" }
  if ($name -eq 'status' -and $resp -notmatch '"isError":true') {
    $st = ($resp | ConvertFrom-Json).result.content[0].text | ConvertFrom-Json
    Assert ($st.save_quota.state -in @('ok', 'near', 'none') -and $st.save_quota.used_last_7_days -ge $count1) "[$($c.id)] status shows save_quota: $($st.save_quota.state), $($st.save_quota.used_last_7_days) of $($st.save_quota.limit)"
  }
  # IT-868: open_text's source is never empty; several matches name the one opened
  if ($name -eq 'open_text' -and $resp -notmatch '"isError":true') {
    $ob = ($resp | ConvertFrom-Json).result.content[0].text | ConvertFrom-Json
    Assert ([string]$ob.source).Trim().Length -gt 0 "[$($c.id)] open_text source is filled: $($ob.source)"
    # IT-933: what it says it added is what the counter shows; it says how it saved
    "    saved: $($ob.saved); part: $($ob.saved_part); chars $(([string]$ob.text).Length), total $($ob.chars_total)$($ob.chars_total_estimate); truncated $($ob.truncated)"
    Assert ($ob.save_quota.added_by_this_call -eq $added) "[$($c.id)] save_quota.added_by_this_call $($ob.save_quota.added_by_this_call) = Report= delta $added"
    if ($c.params.arguments.max_chars -le 800) { Assert ($ob.saved -eq 'window, 1 page' -and $ob.truncated) "[$($c.id)] a small max_chars saves one window page: $($ob.saved)" }
    if ($c.id -eq 101) { Assert ($ob.saved -like 'window, * pages' -and -not $ob.truncated) "[101] the whole text page by page: $($ob.saved)"; $script:paged = $ob.text }
    if ($c.id -eq 102) {
      Assert ($ob.saved -like 'all*' -and -not $ob.truncated) "[102] a short text that max_chars covers is one 'all' save: $($ob.saved)"
      $norm = { param($x) ([string]$x -replace '\s+', ' ').Trim() }
      Assert ((& $norm $script:paged) -eq (& $norm $ob.text)) "[102] the pages of [101] joined are the same text as one 'all' save ($((& $norm $script:paged).Length) / $((& $norm $ob.text).Length) chars)"
    }
    if ($ob.note) { Assert ($ob.opened -and @($ob.candidates).Count -gt 1) "[$($c.id)] several matches: opened and candidates given" }
  }
  if ($name -ne 'search' -and $name -ne 'get_results') { continue }
  $r = $resp | ConvertFrom-Json
  if ($r.result.isError) { if ($name -eq 'get_results' -or $same -or $scope) { Assert $false "[$($c.id)] returned an error" }; continue }
  $body = $r.result.content[0].text | ConvertFrom-Json
  $replies[$c.id] = $body
  if ($widened) {
    $msgs = @($body.responsa_messages) -join ' '
    Assert ($body.total -gt 0 -and $msgs -notmatch 'מוגבל' -and -not $body.scope_warning -and -not $body.note -and -not $body.scope_note) "[$($c.id)] all databases after a books scope: total $($body.total), no limit message, no restart note, no scope_note"
  }
  if ($scope) { Assert ((@($body.scope) -join ' | ') -eq ($scope -join ' | ')) "[$($c.id)] scope is $($scope -join ' | '): $(@($body.scope) -join ' | ')" }
  $ns = @(@($body.results) | Where-Object { $_ } | ForEach-Object { [int]$_.n })
  # IT-868: on Responsa 29, [3:1] is rejected and run once more as [1:3]
  if ($c.id -eq 5) { Assert ($body.ran_as -eq 'נר [1:3] שבת' -and $body.total -gt 0) "[5] distance retried swapped: ran_as $($body.ran_as), total $($body.total)" }
  if ($name -eq 'search') {
    if ($ns.Count -gt 0) { Assert (($ns -join ',') -eq ((1..$ns.Count) -join ',')) "[$($c.id)] search numbered 1..$($ns.Count): $($ns -join ',')" }
  } else {
    $a = $c.params.arguments
    $k = [math]::Min($a['count'], $body.total - $a.from + 1)
    $want = ($a.from..($a.from + $k - 1)) -join ','
    Assert (($ns -join ',') -eq $want) "[$($c.id)] get_results numbered $want`: $($ns -join ',')"
  }
  if ($same) {
    $ref = $replies[$same[0]]
    $refItem = @($ref.results | Where-Object { [int]$_.n -eq $same[1] })
    $mine = @($body.results)
    $match = $refItem.Count -eq 1 -and $mine.Count -ge 1 -and $mine[0].source -eq $refItem[0].source -and $mine[0].snippet -eq $refItem[0].snippet
    Assert $match "[$($c.id)] result $($mine[0].n) is the same source and snippet as result $($same[1]) of [$($same[0])]: $($mine[0].source)"
  }
}
$in.Close()
if (-not $p.WaitForExit(30000)) { 'server did not exit after stdin closed'; $p.Kill() }
"server exit code: $($p.ExitCode); RESPONSA processes left: $(@(Get-Process RESPONSA -EA SilentlyContinue).Count)"
$err = $p.StandardError.ReadToEnd(); if ($err) { "stderr: $err" }
"assertions: $ok passed, $bad failed"
if ($bad -gt 0) { exit 1 }
