#!/usr/bin/env bash
# Runs VaultHawk Server in this terminal (Ctrl+C stops it). Data goes in ./data next to this script.
cd "$(dirname "$0")"
chmod +x ./VaultHawkServer
exec ./VaultHawkServer "$@"
