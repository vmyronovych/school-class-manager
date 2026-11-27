# Select an existing external switch or create one on an administrator-selected adapter.
$admin = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (!$admin.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Відкрийте термінал від імені адміністратора.' }
$switches = @(Get-VMSwitch -SwitchType External)
if ($switches.Count -gt 0) {
    for ($i = 0; $i -lt $switches.Count; $i++) { [Console]::Error.WriteLine("[$($i+1)] $($switches[$i].Name)  $($switches[$i].NetAdapterInterfaceDescription)") }
    [Console]::Error.WriteLine('Введіть номер зовнішнього комутатора мережі класу.')
    $n = [int][Console]::ReadLine()
    if ($n -lt 1 -or $n -gt $switches.Count) { throw 'Невідомий комутатор.' }
    $switches[$n-1].Name
} else {
    $adapters = @(Get-NetAdapter -Physical | Where-Object Status -eq Up)
    for ($i = 0; $i -lt $adapters.Count; $i++) { [Console]::Error.WriteLine("[$($i+1)] $($adapters[$i].Name)") }
    [Console]::Error.WriteLine("Введіть номер дротового адаптера для нового зовнішнього комутатора. Мережевий зв’язок хоста короткочасно перерветься.")
    $n = [int][Console]::ReadLine()
    if ($n -lt 1 -or $n -gt $adapters.Count) { throw 'Невідомий адаптер.' }
    (New-VMSwitch -Name 'SCM-LAN' -NetAdapterName $adapters[$n-1].Name -AllowManagementOS $true).Name
}
