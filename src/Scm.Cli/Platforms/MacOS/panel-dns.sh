set -eu
umask 022
dir=/private/etc/resolver
rule=$dir/$1
/bin/mkdir -p "$dir"
tmp=$(/usr/bin/mktemp "$dir/.scm.XXXXXXXX")
trap '/bin/rm -f "$tmp"' EXIT
printf 'nameserver %s\n' "$2" > "$tmp"
/bin/chmod 644 "$tmp"
if [ -L "$rule" ] || [ -e "$rule" ]; then
    if [ -L "$rule" ] || [ ! -f "$rule" ] || ! /usr/bin/cmp -s "$tmp" "$rule"; then
        printf 'Перевірте чинне правило DNS у %s. Майстер зберіг його без змін.\n' "$rule" >&2
        exit 1
    fi
else
    /bin/ln "$tmp" "$rule"
fi
/usr/bin/dscacheutil -flushcache
/usr/bin/killall -HUP mDNSResponder
