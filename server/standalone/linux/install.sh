#!/usr/bin/env bash
# Installs VaultHawk Server as a systemd service:  sudo ./install.sh
# Program: /opt/vaulthawk-server   Data: /var/lib/vaulthawk-server   Port: 8590
set -euo pipefail
if [ "$(id -u)" -ne 0 ]; then echo "Run this with sudo: sudo ./install.sh"; exit 1; fi
here="$(cd "$(dirname "$0")" && pwd)"

id vaulthawk >/dev/null 2>&1 || useradd --system --home /var/lib/vaulthawk-server --shell /usr/sbin/nologin vaulthawk
mkdir -p /opt/vaulthawk-server /var/lib/vaulthawk-server
systemctl stop vaulthawk-server 2>/dev/null || true
cp -r "$here/VaultHawkServer" "$here/wwwroot" /opt/vaulthawk-server/
[ -f /opt/vaulthawk-server/appsettings.json ] || cp "$here/appsettings.json" /opt/vaulthawk-server/
chmod +x /opt/vaulthawk-server/VaultHawkServer
chown -R vaulthawk:vaulthawk /var/lib/vaulthawk-server
cp "$here/vaulthawk-server.service" /etc/systemd/system/
install -m 755 "$here/uninstall.sh" /usr/local/sbin/vaulthawk-server-uninstall
systemctl daemon-reload
systemctl enable --now vaulthawk-server

ip=$(hostname -I 2>/dev/null | awk '{print $1}')
echo
echo "VaultHawk Server is running."
echo "  Web panel:  http://${ip:-localhost}:8590"
echo "  Status:     systemctl status vaulthawk-server"
echo "  Logs:       journalctl -u vaulthawk-server -f"
echo "  Uninstall:  sudo vaulthawk-server-uninstall   (add --delete-data to remove the data too)"
echo "If a firewall is on, allow port 8590 (for example: sudo ufw allow 8590/tcp)."
