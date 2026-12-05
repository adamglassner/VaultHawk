#!/usr/bin/env bash
# Removes VaultHawk Server. Your data in /var/lib/vaulthawk-server is kept unless you add --delete-data.
#   sudo vaulthawk-server-uninstall  (or sudo ./uninstall.sh from the download)
#   sudo ./uninstall.sh                 remove the server, keep the data
#   sudo ./uninstall.sh --delete-data   remove the server and every account and synced record on it
set -euo pipefail
if [ "$(id -u)" -ne 0 ]; then echo "Run this with sudo: sudo ./uninstall.sh"; exit 1; fi
purge=false
[ "${1:-}" = "--delete-data" ] && purge=true
systemctl disable --now vaulthawk-server 2>/dev/null || true
rm -f /etc/systemd/system/vaulthawk-server.service
systemctl daemon-reload
rm -rf /opt/vaulthawk-server
rm -f /usr/local/sbin/vaulthawk-server-uninstall
if $purge; then
  rm -rf /var/lib/vaulthawk-server
  userdel vaulthawk 2>/dev/null || true
  echo "VaultHawk Server and its data were removed."
else
  echo "VaultHawk Server removed. Data kept in /var/lib/vaulthawk-server (run with --delete-data to remove it too)."
fi
