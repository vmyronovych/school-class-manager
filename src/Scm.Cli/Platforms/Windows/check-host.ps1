# Read-only host checks. Return structured findings even when an individual probe fails.
function Finding($level, $name, $detail) {
    [pscustomobject]@{ Level = $level; Name = $name; Detail = $detail }
}
$rows = @(
    $admin = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    $elevated = $admin.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if ($elevated) { Finding ok 'Права адміністратора' 'Термінал має потрібні права.' }
    else { Finding error 'Права адміністратора' 'Відкрийте PowerShell від імені адміністратора.' }

    try {
        $service = Get-Service vmms -ErrorAction SilentlyContinue
        $feature = if ($elevated) { Get-WindowsOptionalFeature -Online -FeatureName Microsoft-Hyper-V -ErrorAction SilentlyContinue }
        if ($feature -and $feature.State -in @('EnablePending', 'DisablePending')) {
            Finding error 'Hyper-V' 'Збережіть роботу й перезавантажте Windows, щоб завершити зміну Hyper-V.'
        } elseif (($feature -and $feature.State -ne 'Enabled') -or !$service) {
            Finding error 'Hyper-V' 'Увімкніть Hyper-V разом із засобами керування. Після цього перезавантажте Windows.'
        } elseif ($service.Status -ne 'Running') {
            Finding error 'Hyper-V' 'Запустіть службу керування Hyper-V (vmms) і перевірте віртуалізацію в параметрах прошивки.'
        } elseif (!(Get-Command Get-VMSwitch -ErrorAction SilentlyContinue)) {
            Finding error 'Hyper-V' 'Додайте модуль PowerShell для керування Hyper-V.'
        } elseif ((Get-CimInstance Win32_ComputerSystem).HypervisorPresent -eq $false) {
            Finding error 'Hyper-V' 'Гіпервізор не запущено. Перевірте апаратну віртуалізацію та перезавантажте Windows.'
        } else { Finding ok 'Hyper-V' 'Служба керування працює.' }
    } catch { Finding warn 'Hyper-V' 'Не вдалося визначити стан Hyper-V. Перевірте компоненти Windows.' }

    try {
        if ((Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending') -or
            (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired')) {
            Finding warn 'Перезавантаження' 'Windows очікує перезавантаження. Збережіть роботу й перезавантажте ноутбук.'
        }
    } catch { Finding warn 'Перезавантаження' 'Перевірте стан оновлень Windows.' }

    try {
        $active = @(Get-NetAdapter -Physical | Where-Object Status -eq Up)
        # NDIS medium 802.3 = 14, interface type ethernetCsmacd = 6.
        $wired = @($active | Where-Object { $_.NdisPhysicalMedium -eq 14 -or
            ($_.ifType -eq 6 -and $_.NdisPhysicalMedium -notin @(1,9)) })
        if ($wired.Count) { Finding ok 'Дротова мережа' ($wired.Name -join ', ') }
        else { Finding warn 'Дротова мережа' "Активного Ethernet не виявлено. Підключіть кабель і перевірте зв’язок із класом." }
        if (!$active.Count -and (Get-Command Get-VMSwitch -ErrorAction SilentlyContinue) -and $elevated) {
            if (!@(Get-VMSwitch -SwitchType External).Count) { Finding error 'Мережа нової VM' 'Немає зовнішнього комутатора або активного адаптера для його створення.' }
        }
    } catch { Finding warn 'Дротова мережа' 'Перевірте кабель і стан мережевого адаптера.' }

    try {
        $storage = [Environment]::GetEnvironmentVariable('MULTIPASS_STORAGE','Machine')
        if (!$storage) { $storage = $env:ProgramData }
        $drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($storage))
        $gib = [math]::Floor($drive.AvailableFreeSpace / 1GB)
        $level = if ($gib -lt 64) { 'warn' } else { 'ok' }
        Finding $level 'Диск хоста' "На томі $($drive.Name) вільно $gib ГіБ. Типовий розмір диска нової VM — 64 ГіБ. Врахуйте обсяг учнівських робіт."
    } catch { Finding warn 'Диск хоста' 'Перевірте вільне місце на томі сховища Multipass.' }

    try {
        $lines = & "$env:SystemRoot\System32\powercfg.exe" /query SCHEME_CURRENT SUB_SLEEP STANDBYIDLE
        $indices = @($lines | ForEach-Object { if ($_ -match ':\s*0x([0-9a-f]+)\s*$') { [Convert]::ToUInt32($Matches[1],16) } })
        if ($LASTEXITCODE -ne 0 -or $indices.Count -ne 2) { throw 'powercfg' }
        if ($indices[0] -eq 0) { Finding ok 'Сон від мережі' 'Таймер сну вимкнено.' }
        else { Finding warn 'Сон від мережі' "Сон через $([math]::Ceiling($indices[0]/60)) хв. Вимкніть таймер для роботи від електромережі." }
    } catch { Finding warn 'Сон від мережі' 'Перевірте таймер сну в параметрах живлення Windows.' }
)
ConvertTo-Json -InputObject $rows -Compress
