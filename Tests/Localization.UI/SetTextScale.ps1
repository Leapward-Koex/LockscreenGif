param([Parameter(Mandatory)][ValidateRange(100,225)][int]$Percent)

$ErrorActionPreference = 'Stop'
if ($env:USERNAME -notmatch '^LocUI[0-9a-f]{10}$' -or !(Test-Path C:\Input\RunUI.cmd) -or !(Test-Path C:\Results)) {
    throw 'Text scale may only be changed inside the disposable localization test guest.'
}
$key = 'HKCU:\Software\Microsoft\Accessibility'
New-Item -Path $key -Force | Out-Null
New-ItemProperty -Path $key -Name TextScaleFactor -PropertyType DWord -Value $Percent -Force | Out-Null
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class SettingsBroadcast {
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint message, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
}
'@
$unused = [UIntPtr]::Zero
[void][SettingsBroadcast]::SendMessageTimeout([IntPtr]65535, 26, [UIntPtr]::Zero, 'Accessibility', 2, 1000, [ref]$unused)
Write-Output "Requested Windows text scale $Percent% in the disposable account."
