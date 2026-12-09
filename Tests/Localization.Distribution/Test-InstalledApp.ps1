# Windows PowerShell 5.1 guest driver. Exercise the published app using Windows UI Automation.
$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or !(Test-Path 'C:\Packages\expected.json') -or !(Test-Path 'C:\Results')) {
    throw 'This driver runs only in the disposable distribution-test guest.'
}
$log = 'C:\distribution-checks.log'
function Log($message) { Add-Content -Encoding UTF8 -LiteralPath $log -Value $message }
function Until($description,[scriptblock]$probe,[int]$seconds=15) {
    $end = (Get-Date).AddSeconds($seconds)
    do {
        try { $value = & $probe; if ($value) { return $value } } catch [System.Windows.Automation.ElementNotAvailableException] {}
        Start-Sleep -Milliseconds 120
    } while ((Get-Date) -lt $end)
    throw "Timed out waiting for $description."
}
function Find-One($element,$property,$value) {
    $condition = New-Object System.Windows.Automation.PropertyCondition($property,$value)
    $element.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
}
function ByName($element,[string]$name) {
    Find-One $element ([System.Windows.Automation.AutomationElement]::NameProperty) $name
}
function ById($element,[string]$id) {
    Find-One $element ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) $id
}
function Start-TestApp($exe,$expected) {
    $script:appProcess = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
    $script:window = Until "app window $($appProcess.Id)" {
        $appProcess.Refresh()
        if ($appProcess.HasExited) { throw "App exited with $($appProcess.ExitCode)." }
        if ($appProcess.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($appProcess.MainWindowHandle)
        }
    } 30
    # Inspect the first home heading the real process exposes, before opening Settings.
    $heading = Until 'initial home heading' {
        $h = ById $window 'StageHeading'
        if ($h -and $h.Current.Name) { return $h }
    }
    if ($heading.Current.Name -cne $expected.Main_ChooseHeading) {
        throw "Wrong initial heading for $($expected.tag): $($heading.Current.Name)"
    }
    Log "First accessible home heading matched $($expected.tag) for process $($appProcess.Id)."
    $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
}
function Stop-TestApp {
    if ($appProcess -and !$appProcess.HasExited) {
        if (!$appProcess.CloseMainWindow() -or !$appProcess.WaitForExit(12000)) { throw 'Application did not exit normally.' }
    }
}
function Open-LanguagePicker($language) {
    $nav = Until 'Settings navigation' { ById $window 'SettingsItem' }
    if ($nav.Current.Name -cne $language.ShellUI_Settings) { throw 'Unexpected initial Settings navigation label.' }
    $nav.SetFocus()
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Until 'language picker' { ById $window 'LanguagePicker' }
}
function Test-Format($format,$exe) {
    if ((Get-FileHash (Join-Path (Split-Path $exe) 'LockscreenGif.dll')).Hash -ne $spec.hash) { throw "$format assembly differs from the published release." }
    if (Test-Path $preference) {
        # Isolate first-run behavior for the ZIP from the preceding MSI using this guest's preference only.
        Move-Item -LiteralPath $preference -Destination 'C:\Results\previous-format-language.json'
    }
    Start-TestApp $exe $first
    $picker = Open-LanguagePicker $first
    $beforeId = $appProcess.Id
    for ($i=0; $i -lt $spec.expected.Count; $i++) {
        $entry = $spec.expected[$i]
        $picker.SetFocus()
        $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        [System.Windows.Forms.SendKeys]::SendWait('{HOME}')
        if ($i -gt 0) { [System.Windows.Forms.SendKeys]::SendWait(('{DOWN ' + $i + '}')) }
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
        Until "$format translated picker and shell $($entry.tag)" {
            $nav = ById $window 'SettingsItem'
            $choice = ById $window 'LanguagePicker'
            # WinUI exposes the ComboBox header as its accessible name. The selected native name
            # is the SelectionItem of the native ComboBox, separate from its header.
            if ($nav.Current.Name -cne $entry.ShellUI_Settings -or
                ($choice.Current.Name -cne $entry.SettingsUI_Language -and !(ByName $window $entry.SettingsUI_Language))) { return $false }
            $items = $choice.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
            $items.Count -eq 1 -and $items[0].Current.Name -ceq $entry.nativeName
        } | Out-Null
        if ($appProcess.HasExited -or $appProcess.Id -ne $beforeId) { throw 'Switching restarted the app.' }
        if ((Get-Content -Raw -Encoding UTF8 $preference | ConvertFrom-Json) -cne $entry.tag) { throw 'Saved language differs from the picker.' }
        Log "$format $($entry.tag) passed: native selection, translated navigation and Settings, saved preference, same process."
    }
    Stop-TestApp
    Start-TestApp $exe $spec.expected[-1]
    Stop-TestApp
    Log "$format offline restart passed."

    # The preceding process saved the last non-English selection. Simulate a transient read error on the next real launch.
    $english = $spec.expected[0]
    $original = [IO.File]::ReadAllText($preference)
    $locked = [IO.File]::Open($preference, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
    try { Start-TestApp $exe $english } finally { $locked.Dispose() }
    if ([IO.File]::ReadAllText($preference) -cne $original) { throw 'Starting the app replaced the unreadable preference.' }
    $picker = Open-LanguagePicker $english
    if ([IO.File]::ReadAllText($preference) -cne $original) { throw 'Opening Settings replaced the unreadable preference.' }
    $menu = $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $picker.SetFocus()
    $menu.Expand()
    if ([IO.File]::ReadAllText($preference) -cne $original) { throw 'Opening the picker replaced the unreadable preference.' }
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    Until 'dismissed picker' { $menu.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } | Out-Null
    if ([IO.File]::ReadAllText($preference) -cne $original) { throw 'Dismissing the picker replaced the unreadable preference.' }
    $picker.SetFocus()
    $menu.Expand()
    $menu.Collapse()
    Until 'closed picker' { $menu.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } | Out-Null
    if ([IO.File]::ReadAllText($preference) -cne $original) { throw 'Closing the picker replaced the unreadable preference.' }
    $picker.SetFocus()
    $menu.Expand()
    if ($format -eq 'MSI') {
        [System.Windows.Forms.SendKeys]::SendWait('{HOME}{ENTER}')
    } else {
        $selection = $picker.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
        $current = $selection.Current.GetSelection()[0]
        if ($current.Current.Name -cne $english.nativeName) { throw 'English was not the selected native item in the open popup.' }
        # SelectionPattern can return an offscreen data peer. Use the realized row's screen
        # bounds. WinUI may expose either the item or its app-owned PopupHost to hit testing.
        $point = Until 'visible English row under the pointer' {
            $popup = ById $window 'Popup'
            if (!$popup) { return }
            $name = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $english.nativeName)
            foreach ($element in $popup.FindAll([System.Windows.Automation.TreeScope]::Descendants, $name)) {
                $bounds = $element.Current.BoundingRectangle
                if ($bounds.IsEmpty -or $bounds.Width -le 0 -or $bounds.Height -le 0) { continue }
                $center = New-Object System.Windows.Point(($bounds.X + $bounds.Width / 2), ($bounds.Y + $bounds.Height / 2))
                $hit = [System.Windows.Automation.AutomationElement]::FromPoint($center)
                if ($hit.Current.ProcessId -eq $appProcess.Id -and $hit.Current.Name -ceq 'PopupHost') { return $center }
                while ($hit) {
                    if ($hit.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem -and $hit.Current.Name -ceq $english.nativeName) {
                        return $center
                    }
                    $hit = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($hit)
                }
            }
        }
        if (![RecoveryTestMouse]::SetPhysicalCursorPos([int]$point.X, [int]$point.Y)) { throw 'Could not move the pointer to the selected language.' }
        [RecoveryTestMouse]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
        [RecoveryTestMouse]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
        Until 'popup closed by clicking the English row' { $menu.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } | Out-Null
    }
    Until 'explicit English selection saved' { ([IO.File]::ReadAllText($preference) | ConvertFrom-Json) -ceq $english.tag } | Out-Null
    Stop-TestApp
    Start-TestApp $exe $english
    Stop-TestApp
    $inputMethod = if ($format -eq 'MSI') { 'keyboard' } else { 'mouse' }
    Log "$format preserved the locked preference through startup, Settings, Escape and popup dismissal, then restored English selected by $inputMethod on restart."
}
try {
    Log "Sandbox driver running in Windows session $([Diagnostics.Process]::GetCurrentProcess().SessionId)."
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class RecoveryTestMouse {
    [DllImport("user32.dll")] public static extern bool SetPhysicalCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
}
'@
    $spec = Get-Content -Raw -Encoding UTF8 C:\Packages\expected.json | ConvertFrom-Json
    $preference = "$env:LOCALAPPDATA\LockscreenGif\language.json"
    if (Test-Path $preference) { throw 'Expected a clean guest profile.' }
    $addresses = @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -ne '127.0.0.1' })
    if ($addresses.Count) { throw 'Unexpected IPv4 interface in offline guest.' }
    # Use the framework-dependent distribution as shipped with a guest-local offline runtime.
    $env:DOTNET_ROOT = 'C:\Dotnet'
    robocopy.exe C:\Runtime $env:DOTNET_ROOT /E /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying the offline runtime failed ($LASTEXITCODE)." }
    $env:DOTNET_ROOT_X64 = $env:DOTNET_ROOT
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    # Add a supported non-English preference in the disposable profile before either format opens.
    # German app resources must work even when German Windows display resources are absent.
    $preferred = New-WinUserLanguageList -Language 'de-DE'
    $preferred.Add('en-US')
    Set-WinUserLanguageList $preferred -Force
    $win = @([Windows.System.UserProfile.GlobalizationPreferences,Windows.System.UserProfile,ContentType=WindowsRuntime]::Languages)
    $first = $spec.expected | Where-Object { $_.tag -eq $win[0] } | Select-Object -First 1
    if (!$first -and $win[0] -like 'en-*') { $first = $spec.expected[0] }
    if (!$first) { throw "Unrecognized first guest Windows language $($win -join ', ')." }
    Log "Offline Windows language order $($win -join ', '), runtime $(& C:\Dotnet\dotnet.exe --list-runtimes), $($spec.expected.Count) languages."
    Copy-Item -LiteralPath 'C:\Packages\app.msi' -Destination C:\app.msi
    $msi = Start-Process -FilePath msiexec.exe -ArgumentList '/i C:\app.msi /qn /norestart APPDIR=C:\Installed /L*v C:\Results\install.log' -Wait -PassThru
    if ($msi.ExitCode -notin @(0,3010)) { throw "MSI installation failed ($($msi.ExitCode))." }
    Log "MSI installation returned $($msi.ExitCode)."
    Test-Format 'MSI' 'C:\Installed\LockscreenGif.exe'
    $uninstall = Start-Process msiexec.exe -ArgumentList '/x C:\app.msi /qn /norestart /L*v C:\Results\uninstall.log' -PassThru -Wait
    if ($uninstall.ExitCode -notin @(0,3010)) { throw "MSI removal failed ($($uninstall.ExitCode))." }
    Expand-Archive -LiteralPath 'C:\Packages\app.zip' -DestinationPath C:\Extracted
    Test-Format 'ZIP' 'C:\Extracted\LockscreenGif.exe'
    $outcome = 'PASS'
} catch {
    Log ($_ | Out-String)
    Log $_.ScriptStackTrace
    try {
        if ($window) {
            $nodes = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            foreach ($node in $nodes | Select-Object -First 80) { Log "UI $($node.Current.ControlType.ProgrammaticName) $($node.Current.AutomationId) $($node.Current.Name)" }
        }
        Get-WinEvent -FilterHashtable @{LogName='Application'; Level=2} -MaxEvents 6 -ErrorAction SilentlyContinue |
            Format-List ProviderName, Message | Out-String | Add-Content -Encoding utf8 $log
    } catch {}
    $outcome = 'FAIL'
} finally {
    # Publish completed output once; a host log reader must never contend with guest test writes.
    Copy-Item -LiteralPath $log -Destination 'C:\Results\checks.log'
    Set-Content C:\Results\finished.txt $outcome
}
