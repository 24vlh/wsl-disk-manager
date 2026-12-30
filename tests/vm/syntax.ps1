# Reads the text of each script and says what PowerShell cannot understand. It never runs one. Use only: pwsh -NoProfile -File syntax.ps1 FILE...
# The test VM has PowerShell 5.1, so what only version 7 knows is a fault too. So is a script that would also run outside the test VM.
$new = 'AndAnd', 'OrOr', 'QuestionQuestion', 'QuestionQuestionEquals', 'QuestionDot', 'QuestionLBracket', 'QuestionMark'
$bad = 0
foreach ($file in $args) {
    $tokens = $null; $faults = $null
    $text = [IO.File]::ReadAllText($file)
    [void][Management.Automation.Language.Parser]::ParseInput($text, [ref]$tokens, [ref]$faults)
    if (!$text.Contains("if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw")) { $bad++; "${file}: it does not stop outside the test VM" }
    foreach ($fault in $faults) { $bad++; "${file}:$($fault.Extent.StartLineNumber): $($fault.Message)" }
    foreach ($token in $tokens) { if ("$($token.Kind)" -in $new) { $bad++; "${file}:$($token.Extent.StartLineNumber): '$($token.Text)' needs PowerShell 7" } }
}
exit [Math]::Min($bad, 100)
