#!/usr/bin/env bash
set -e
DIR="$(cd "$(dirname "$0")" && pwd)"
cd "$DIR"
if [ -d ".millennium/dist" ] && [ ! -e ".millennium/Dist" ] && [ ! -L ".millennium/Dist" ]; then
  ln -sfn dist ".millennium/Dist"
elif [ -d ".millennium/Dist" ] && [ ! -e ".millennium/dist" ] && [ ! -L ".millennium/dist" ]; then
  ln -sfn Dist ".millennium/dist"
fi
chmod -R u+rwX,go+rX "$DIR"
chmod u+x,go+rx "$DIR/linux-fix.sh" 2>/dev/null || true
echo "[Repage SteamGrid] Permissions and links (.millennium/dist <-> Dist) fixed in: $DIR"
echo "Restart Steam to load the plugin."
