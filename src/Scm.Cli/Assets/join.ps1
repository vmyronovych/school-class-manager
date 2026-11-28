$identity = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (!$identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Відкрийте PowerShell від імені локального адміністратора.' }
$site = Get-Content -LiteralPath (Join-Path $env:SCM_KIT 'school.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$pc = Get-CimInstance Win32_ComputerSystem
if ($pc.DomainRole -gt 1) { throw 'Ця команда призначена для робочої станції.' }
if ($pc.PartOfDomain -and $pc.Domain -ne $site.realm) { throw "Комп’ютер належить до іншого домену." }
$fqdn = "school-server.$($site.realm)"
$dc = @(Resolve-DnsName -Name "_ldap._tcp.dc._msdcs.$($site.realm)" -Type SRV -Server $site.address -DnsOnly |
    Where-Object { $_.NameTarget -and $_.NameTarget.TrimEnd('.') -eq $fqdn })
$ip = @(Resolve-DnsName -Name $fqdn -Type A -Server $site.address -DnsOnly | Where-Object IPAddress -eq $site.address)
if (!$dc.Count -or !$ip.Count) { throw 'Сервер DNS не підтвердив адресу контролера домену.' }
$adapters = @(Get-NetAdapter | Where-Object Status -eq Up)
for ($i=0; $i -lt $adapters.Count; $i++) { Write-Host "[$($i+1)] $($adapters[$i].Name)" }
if (!$adapters.Count) { throw 'Немає активного мережевого адаптера.' }
$prompt = 'Номер адаптера шкільної мережі'
if ($adapters.Count -eq 1) { $prompt += ' [1]' }
$answer = Read-Host $prompt
if ($null -eq $answer) { throw 'Ввід скасовано.' }
$n = if ($answer -eq '' -and $adapters.Count -eq 1) { 1 } else { [int]$answer }
if ($n -lt 1 -or $n -gt $adapters.Count) { throw 'Невідомий мережевий адаптер.' }
$adapter = $adapters[$n-1]
$dns = Get-DnsClientServerAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4
$old = @($dns.ServerAddresses)
$regPath = "HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\$(([guid]$adapter.InterfaceGuid).ToString('B'))"
$staticDns = (Get-ItemProperty -LiteralPath $regPath -Name NameServer -ErrorAction SilentlyContinue).NameServer
$changed = ($old.Count -ne 1 -or $old[0] -ne $site.address)
$joined = $false
try {
    if ($changed) { $dns | Set-DnsClientServerAddress -ServerAddresses $site.address }
    $credential = Get-Credential -UserName "$($site.domain)\Administrator" -Message 'Обліковий запис для приєднання ПК і додавання до групи агентів'
    if (!$credential) { throw 'Ввід скасовано.' }
    Add-Type -AssemblyName System.DirectoryServices.Protocols
    $ldap = [DirectoryServices.Protocols.LdapConnection]::new($fqdn)
    try {
        $ldap.AuthType = [DirectoryServices.Protocols.AuthType]::Negotiate
        $ldap.SessionOptions.ProtocolVersion = 3
        $ldap.SessionOptions.Signing = $true
        $ldap.SessionOptions.Sealing = $true
        $ldap.Bind($credential.GetNetworkCredential())
        $base = (($site.realm.Split('.') | ForEach-Object { "DC=$_" }) -join ',')
        function Find-Entry($filter) {
            $request = [DirectoryServices.Protocols.SearchRequest]::new($base, $filter, 'Subtree', [string[]]@('memberOf'))
            $entries = $ldap.SendRequest($request).Entries
            if ($entries.Count -ne 1) { throw "Запис домену відсутній або неоднозначний: $filter" }
            return $entries[0]
        }
        $group = Find-Entry '(&(objectClass=group)(sAMAccountName=scm-agent-computers))'
        if (!$pc.PartOfDomain) {
            Add-Computer -DomainName $site.realm -Server $fqdn -Credential $credential -ErrorAction Stop
            $joined = $true
        }
        $computer = Find-Entry ('(&(objectClass=computer)(sAMAccountName=' + $env:COMPUTERNAME + '$))')
        $groups = $computer.Attributes['memberOf']
        if (!$groups -or $groups.GetValues([string]) -notcontains $group.DistinguishedName) {
            $change = [DirectoryServices.Protocols.DirectoryAttributeModification]::new()
            $change.Name = 'member'
            $change.Operation = [DirectoryServices.Protocols.DirectoryAttributeOperation]::Add
            [void]$change.Add([string]$computer.DistinguishedName)
            $request = [DirectoryServices.Protocols.ModifyRequest]::new($group.DistinguishedName, $change)
            [void]$ldap.SendRequest($request)
        }
    } finally { $ldap.Dispose() }
    $ca = Join-Path $env:SCM_KIT 'school-ca.cer'
    Import-Certificate -FilePath $ca -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
    $health = Invoke-RestMethod -Uri "https://${fqdn}:8443/healthz" -TimeoutSec 15
    if (!$health.ok) { throw 'Панель не підтвердила готовність.' }
    $msi = Join-Path $env:SCM_KIT $site.msi
    $result = Start-Process "$env:SystemRoot\System32\msiexec.exe" -ArgumentList "/i `"$msi`" /qn /norestart" -Wait -PassThru
    if ($result.ExitCode -notin @(0,3010)) { throw "Помилка встановлення MSI: $($result.ExitCode)" }
    if ((Get-Service ScmAgent).Status -ne 'Running') { Start-Service ScmAgent }
    Write-Host "Агент установлено. Збережіть відкриті файли й перезавантажте ПК. У панелі відкрийте «Комп’ютери» та перевірте час звіту."
} catch {
    if ($changed -and !$joined -and !$pc.PartOfDomain) {
        if ($staticDns) { $dns | Set-DnsClientServerAddress -ServerAddresses $old }
        else { $dns | Set-DnsClientServerAddress -ResetServerAddresses }
    }
    if ($joined) { Write-Warning 'ПК уже приєднано до домену. Перезавантажте його й повторіть scm join.' }
    throw
}
