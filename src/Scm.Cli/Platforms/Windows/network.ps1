# Select an existing external switch or create one on an administrator-selected adapter.
$admin = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (!$admin.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Відкрийте термінал від імені адміністратора.' }
function Read-NetworkIndex([int]$count, [string]$message) {
    if ($count -eq 0) { throw 'Немає доступних мережевих адаптерів.' }
    if ($count -eq 1) { $message += ' [1]' }
    [Console]::Error.WriteLine($message)
    $answer = [Console]::ReadLine()
    if ($null -eq $answer) { throw 'Ввід скасовано.' }
    if ($answer -eq '' -and $count -eq 1) { return 1 }
    $n = [int]$answer
    if ($n -lt 1 -or $n -gt $count) { throw 'Невідомий номер.' }
    return $n
}
$switches = @(Get-VMSwitch -SwitchType External)
if ($switches.Count -gt 0) {
    for ($i = 0; $i -lt $switches.Count; $i++) { [Console]::Error.WriteLine("[$($i+1)] $($switches[$i].Name)  $($switches[$i].NetAdapterInterfaceDescription)") }
    $n = Read-NetworkIndex $switches.Count 'Введіть номер зовнішнього комутатора мережі класу.'
    $switches[$n-1].Name
} else {
    $adapters = @(Get-NetAdapter -Physical | Where-Object Status -eq Up)
    for ($i = 0; $i -lt $adapters.Count; $i++) { [Console]::Error.WriteLine("[$($i+1)] $($adapters[$i].Name)") }
    [Console]::Error.WriteLine("Мережевий зв’язок хоста короткочасно перерветься.")
    $n = Read-NetworkIndex $adapters.Count 'Введіть номер дротового адаптера для нового зовнішнього комутатора.'
    (New-VMSwitch -Name 'SCM-LAN' -NetAdapterName $adapters[$n-1].Name -AllowManagementOS $true).Name
}
