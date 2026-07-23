import json
import os
import re
from datetime import datetime, timezone
from pathlib import Path

from flask import Flask, jsonify, render_template, request


app = Flask(__name__)

CONFIG_PATH = Path(os.getenv("KSA_CONFIG_PATH", "/data/server_config.json"))
LOG_DIR = Path(os.getenv("KSA_LOG_DIR", "/data/logs"))
OPERATOR_GROUPS = {
    group.strip().lower()
    for group in os.getenv("KSA_OPERATOR_GROUPS", "ksa-operators").split(",")
    if group.strip()
}
OPERATOR_USERS = {
    username.strip().lower()
    for username in os.getenv("KSA_OPERATOR_USERS", "").split(",")
    if username.strip()
}

JOIN_RE = re.compile(r"Player joined: (?P<name>.+?) \(")
LEAVE_RE = re.compile(r"Player disconnected: (?P<name>.+?)\s*$")
AUTH_RE = re.compile(
    r"Player authenticated: (?P<temporary>.+?) -> (?P<name>.+?)\s*$"
)
START_RE = re.compile(r"Starting on port (?P<port>\d+), max players: (?P<max>\d+)")
TIME_RE = re.compile(r"^\[(?P<time>\d{2}:\d{2}:\d{2}(?:\.\d+)?)\]")


def identity():
    username = request.headers.get("Remote-User", "unknown")
    groups = {
        group.strip().lower()
        for group in request.headers.get("Remote-Groups", "").split(",")
        if group.strip()
    }
    return {
        "username": username,
        "display_name": request.headers.get("Remote-Name", ""),
        "groups": sorted(groups),
        "operator": (
            username.strip().lower() in OPERATOR_USERS
            or bool(groups & OPERATOR_GROUPS)
        ),
    }


def latest_log():
    logs = sorted(LOG_DIR.glob("server_*.log"), key=lambda path: path.stat().st_mtime)
    return logs[-1] if logs else None


def read_log_lines():
    path = latest_log()
    if not path:
        return None, []
    return path, path.read_text(encoding="utf-8", errors="replace").splitlines()


def server_snapshot():
    config = {}
    if CONFIG_PATH.exists():
        config = json.loads(CONFIG_PATH.read_text(encoding="utf-8-sig"))

    path, lines = read_log_lines()
    players = {}
    recent = []
    started = False

    for line in lines:
        if START_RE.search(line):
            started = True
        joined = JOIN_RE.search(line)
        if joined:
            name = joined.group("name")
            players[name] = True
            recent.append({"name": name, "event": "joined", "time": event_time(line)})
        authenticated = AUTH_RE.search(line)
        if authenticated:
            temporary = authenticated.group("temporary")
            name = authenticated.group("name")
            players.pop(temporary, None)
            players[name] = True
            for event in recent:
                if event["name"] == temporary:
                    event["name"] = name
            recent.append(
                {"name": name, "event": "authenticated", "time": event_time(line)}
            )
        left = LEAVE_RE.search(line)
        if left:
            name = left.group("name")
            players.pop(name, None)
            recent.append({"name": name, "event": "left", "time": event_time(line)})

    modified = datetime.fromtimestamp(path.stat().st_mtime, timezone.utc) if path else None
    return {
        "online": started,
        "server_name": config.get("ServerName", config.get("serverName", "KSA Multiplayer Server")),
        "port": config.get("Port", config.get("port", 7777)),
        "public_hostname": os.getenv("KSA_PUBLIC_HOSTNAME", "ksa.example.com"),
        "max_players": config.get("MaxPlayers", config.get("maxPlayers", 8)),
        "system": config.get(
            "SystemDisplayName",
            config.get("systemDisplayName", config.get("SystemId", config.get("systemId", "Unknown"))),
        ),
        "motd": config.get("Motd", config.get("motd", "")),
        "authentication": (
            config.get("oidcDisplayName", "Browser login")
            if config.get("requireOidc", False)
            else ("Password" if config.get("password", "") else "None")
        ),
        "players": sorted(players),
        "recent": list(reversed(recent[-12:])),
        "started_at": modified.isoformat() if modified else None,
        "checked_at": datetime.now(timezone.utc).isoformat(),
    }


def event_time(line):
    match = TIME_RE.match(line)
    return match.group("time") if match else ""


@app.get("/")
def index():
    return render_template("index.html", identity=identity())


@app.get("/api/status")
def status():
    return jsonify(server_snapshot())


@app.get("/api/logs")
def logs():
    user = identity()
    if not user["operator"]:
        return jsonify({"error": "Operator permission required"}), 403
    _, lines = read_log_lines()
    sanitized = [re.sub(r"\([^)]*(?:\.|:)[^)]*\)", "(address hidden)", line) for line in lines[-100:]]
    return jsonify({"lines": sanitized})


@app.get("/health")
def health():
    return jsonify({"ok": True})


@app.after_request
def disable_live_data_caching(response):
    if request.path.startswith("/api/"):
        response.headers["Cache-Control"] = (
            "no-store, no-cache, must-revalidate, max-age=0"
        )
        response.headers["Pragma"] = "no-cache"
        response.headers["Expires"] = "0"
    return response
