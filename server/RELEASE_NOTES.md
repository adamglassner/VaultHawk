Your own server for VaultHawk, the Bytehawk password manager: keeps your vault the same on every PC you use, and adds shared collections, Secure Send links and emergency access, with an account for each person and a web panel to run it. Everything is end-to-end encrypted: devices lock it before sending, so the server can't read it. See [server/README.md](https://github.com/adamglassner/VaultHawk/blob/main/server/README.md) for setup.

**Downloads**

- **VaultHawkServer-<version>-Setup.exe**: Windows installer. Installs a Windows service, can open the firewall for your home network, and opens the web panel.
- **VaultHawkServer-<version>-win-x64.zip**: Windows without installing. Run `Start-VaultHawk-Server.cmd`.
- **VaultHawkServer-<version>-linux-x64.tar.gz** / **linux-arm64.tar.gz**: Linux and Raspberry Pi. `sudo ./install.sh` sets up a systemd service.
- **Docker**: `docker run -d --name vaulthawk --restart unless-stopped -p 8590:8590 -v vaulthawk-data:/data ghcr.io/adamglassner/vaulthawk-server:latest`

Then open `http://<server>:8590` to create the admin account, and make an invite for each person (or turn on open sign-up).

**What's new in 1.0.0**

- First release. Accounts with invites or open sign-up, end-to-end encrypted sync of the vault, shared collections with view/edit/manage access and an activity log, Secure Send (text and files up to 50 MB, expiry, view limits, passwords, a web page that decrypts in the browser), emergency access (view or take over, 1–90 day waiting period), recovery keys, a web panel (overview, users, devices, invites, settings, logs, backup, stop and restart), Windows service, Linux systemd service and Docker image for x64 and ARM64. Needs VaultHawk 0.5.0 or later.
