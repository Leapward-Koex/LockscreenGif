param([Parameter(Mandatory)][ValidateRange(100,225)][int]$Percent, [switch]$AsTestUser)
$ErrorActionPreference = 'Stop'
if (!(Test-Path C:\Input\RunUI.cmd) -or !(Test-Path C:\Results) -or !(Test-Path C:\TestApp\LockscreenGif.exe)) {
    throw 'This driver requires the disposable Windows Sandbox test folders.'
}

if (!$AsTestUser) {
    if ($env:USERNAME -ne 'WDAGUtilityAccount') { throw 'Expected the Windows Sandbox account.' }
    # The default Sandbox account is elevated. Windows disables app notifications for its token.
    # Use an ordinary user on the same interactive desktop to exercise the notification broker.
    $account = 'LocUI' + [guid]::NewGuid().ToString('N').Substring(0,10)
    $password = ConvertTo-SecureString ([guid]::NewGuid().ToString('N') + 'Aa9!') -AsPlainText -Force
    New-LocalUser -Name $account -Password $password | Out-Null
    Add-LocalGroupMember -SID S-1-5-32-545 -Member $account
    $credential = [pscredential]::new("$env:COMPUTERNAME\$account", $password)
    $worker = Start-Process powershell.exe -Credential $credential -LoadUserProfile -WorkingDirectory C:\TestApp -WindowStyle Hidden -PassThru -Wait -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File C:\TestApp\RunStandardUser.ps1 -Percent $Percent -AsTestUser"
    exit $worker.ExitCode
}

if ($env:USERNAME -notmatch '^LocUI[0-9a-f]{10}$' -or ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Expected the disposable standard account.'
}
try {
    & C:\TestApp\SetTextScale.ps1 -Percent $Percent
    foreach ($resultFile in 'result.txt','restart.txt') {
        $process = Start-Process C:\TestApp\LockscreenGif.exe -WorkingDirectory C:\TestApp -WindowStyle Hidden -PassThru -Wait
        $path = Join-Path C:\Results $resultFile
        if ($process.ExitCode -ne 0 -or !(Test-Path $path) -or (Get-Content -LiteralPath $path -Raw).Trim() -ne 'PASS') {
            throw "WinUI process exited $($process.ExitCode) without a pass in $resultFile"
        }
    }
}
catch {
    $_.Exception.ToString() | Set-Content C:\Results\standard-user-error.txt
    exit 1
}
