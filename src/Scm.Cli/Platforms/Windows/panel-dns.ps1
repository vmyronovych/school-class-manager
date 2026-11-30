$namespace = ".$env:SCM_REALM"
$address = $env:SCM_ADDRESS
$rules = @(Get-DnsClientNrptRule | Where-Object { $_.Namespace -contains $namespace })
$effective = @(Get-DnsClientNrptPolicy -Effective | Where-Object { $_.Namespace -contains $namespace })
foreach ($rule in ($rules + $effective)) {
    if (@($rule.NameServers).Count -ne 1 -or $rule.NameServers -ne $address) {
        throw "Для $namespace уже є інше правило DNS. Перевірте його в політиці Windows."
    }
}
if ($rules.Count -eq 0 -and $effective.Count -eq 0) {
    Add-DnsClientNrptRule -Namespace $namespace -NameServers $address -DisplayName "School Class Manager ($namespace)"
}
Clear-DnsClientCache
