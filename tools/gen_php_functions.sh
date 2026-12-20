#!/bin/sh
# Writes data/php-functions.txt with the php of this machine: the list for those who have no php.exe. Needs the usual extensions.
cd "$(dirname "$0")/.." || exit 1
python3 - <<'PY' > /tmp/acn-dump.php
import re
s = open("src/Core/PhpCode.cs", encoding="utf-8").read()
print(re.search(r'DumpScript = @"(.*?)^";', s, re.S | re.M).group(1).replace('""', '"'))
PY
php /tmp/acn-dump.php | grep -v -E '^(dl|opcache_|pcntl_|posix_|readline|cli_|sapi_windows|acn_|shm|sem_|msg_|pg_)' > data/php-functions.txt
wc data/php-functions.txt
