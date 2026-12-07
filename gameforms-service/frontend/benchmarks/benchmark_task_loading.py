#!/usr/bin/env python3
"""Repeatable browser benchmark for GameForms startup and selected-game task loading.

Example (run from any directory inside this Git clone):
  python3 gameforms-service/frontend/benchmarks/benchmark_task_loading.py \
    --baseline fe9e7e913dbbf2bff4427e543d18c7966c909be5 --candidate HEAD --trials 3

Requires Python Playwright and its Chromium browser; neither is an application dependency.
The local HTTP fixture is synthetic and does not measure PostgreSQL or production networking.
"""

from __future__ import annotations

import argparse
import json
import platform
import statistics
import subprocess
import threading
import time
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[3]
FRONTEND = "gameforms-service/frontend"
DEFAULT_BASELINE = "fe9e7e913dbbf2bff4427e543d18c7966c909be5"
GAME_COUNT = 50
TASKS_PER_GAME = 50
SETS_PER_GAME = 500
FORMS_PER_SET = 5
PAGE_SIZE = 20
GAME_PAGE_SIZE = 20
FIXTURE_LATENCY_MS = 5
STATIC_FILES = {"/": "index.html", "/index.html": "index.html", "/styles.css": "styles.css", "/app.js": "app.js"}


def git_text(revision: str, relative_path: str) -> str:
    if revision.upper() in {"WORKTREE", "WORKING-TREE"}:
        return (ROOT / relative_path).read_text(encoding="utf-8")
    return subprocess.check_output(
        ["git", "show", f"{revision}:{relative_path}"], cwd=ROOT, text=True, encoding="utf-8"
    )


def full_sha(revision: str) -> str:
    if revision.upper() in {"WORKTREE", "WORKING-TREE"}:
        return subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip() + " (worktree)"
    return subprocess.check_output(["git", "rev-parse", revision], cwd=ROOT, text=True).strip()


def fixtures() -> tuple[list[dict], list[dict]]:
    games = []
    tasks = []
    created_at = "2025-01-01T00:00:00Z"
    for game_id in range(1, GAME_COUNT + 1):
        games.append({
            "id": game_id,
            "name": f"Fixture game {game_id:03d}",
            "description": "Repeatable synthetic benchmark game.",
            "rules": "Read each condition carefully.",
            "formRules": "Write clearly.",
            "status": "Published",
            "createdAt": created_at,
            "taskCount": TASKS_PER_GAME,
            "publishedTaskCount": TASKS_PER_GAME,
        })
        for task_no in range(1, TASKS_PER_GAME + 1):
            tasks.append({
                "id": game_id * 10_000 + task_no,
                "gameId": game_id,
                "title": f"Task {task_no:03d} for game {game_id:03d}",
                "condition": (f"Synthetic condition for game {game_id}, task {task_no}. "
                              "This repeated text makes the response size stable and representative. " * 3),
                "correctAnswer": f"benchmark-answer-{game_id:03d}-{task_no:03d}",
                "points": (task_no % 10) + 1,
                "status": "Published",
                "createdAt": created_at,
            })
    return list(reversed(games)), list(reversed(tasks))


GAMES, TASKS = fixtures()


def json_bytes(value: object) -> bytes:
    return json.dumps(value, ensure_ascii=False, separators=(",", ":")).encode("utf-8")


def api_payload(path: str, query: dict[str, list[str]]) -> tuple[int, object]:
    if path == "/api/games":
        if "page" not in query and "pageSize" not in query:
            return 200, GAMES
        page = max(1, int(query.get("page", ["1"])[0]))
        page_size = max(1, min(100, int(query.get("pageSize", [str(GAME_PAGE_SIZE)])[0])))
        start = (page - 1) * page_size
        return 200, {
            "items": GAMES[start:start + page_size],
            "page": page,
            "pageSize": page_size,
            "totalCount": GAME_COUNT,
            "publishedGameCount": GAME_COUNT,
            "taskCount": GAME_COUNT * TASKS_PER_GAME,
            "publishedTaskCount": GAME_COUNT * TASKS_PER_GAME,
        }
    if path == "/api/tasks":
        game_id = query.get("gameId", [None])[0]
        selected = TASKS if game_id is None else [task for task in TASKS if task["gameId"] == int(game_id)]
        return 200, selected
    if path == "/api/formsets":
        game_id = int(query.get("gameId", ["0"])[0])
        page = max(1, int(query.get("page", ["1"])[0]))
        page_size = max(1, min(100, int(query.get("pageSize", [str(PAGE_SIZE)])[0])))
        indices = list(range(SETS_PER_GAME, 0, -1))
        start = (page - 1) * page_size
        items = [{
            "id": game_id * 1_000 + set_no,
            "gameId": game_id,
            "teamId": f"team-{set_no:04d}",
            "status": "Created",
            "createdAt": "2025-01-02T00:00:00Z",
        } for set_no in indices[start:start + page_size]]
        return 200, {"items": items, "page": page, "pageSize": page_size, "totalCount": SETS_PER_GAME}
    if path == "/api/forms":
        set_ids = [int(value) for value in query.get("formSetIds", [])]
        result = []
        for set_id in set_ids:
            game_id, set_no = divmod(set_id, 1_000)
            for task_no in range(1, FORMS_PER_SET + 1):
                task_id = game_id * 10_000 + task_no
                result.append({
                    "id": set_id * 10 + task_no,
                    "formSetId": set_id,
                    "taskId": task_id,
                    "taskTitle": f"Task {task_no:03d} for game {game_id:03d}",
                    "status": "Created",
                    "createdAt": "2025-01-03T00:00:00Z",
                })
        return 200, result
    return 404, {"error": "Unknown synthetic API route."}


def make_server(revision: str) -> tuple[ThreadingHTTPServer, threading.Thread]:
    assets = {path: git_text(revision, f"{FRONTEND}/{name}").encode("utf-8") for path, name in STATIC_FILES.items()}

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, _format: str, *_args: object) -> None:
            return

        def send_body(self, status: int, body: bytes, content_type: str) -> None:
            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(body)

        def do_GET(self) -> None:  # noqa: N802 - BaseHTTPRequestHandler API
            parsed = urlsplit(self.path)
            if parsed.path.startswith("/api/"):
                time.sleep(FIXTURE_LATENCY_MS / 1_000)
                status, payload = api_payload(parsed.path, parse_qs(parsed.query))
                self.send_body(status, json_bytes(payload), "application/json; charset=utf-8")
                return
            asset = assets.get(parsed.path)
            if asset is None:
                self.send_error(404)
                return
            content_type = "text/css; charset=utf-8" if parsed.path == "/styles.css" else "text/html; charset=utf-8"
            if parsed.path == "/app.js":
                content_type = "text/javascript; charset=utf-8"
            self.send_body(200, asset, content_type)

    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    return server, thread


def median(values: list[float]) -> float:
    return round(statistics.median(values), 2)


def run_revision(browser, revision: str, trials: int) -> dict:
    server, thread = make_server(revision)
    base_url = f"http://127.0.0.1:{server.server_port}"
    startup_ms: list[float] = []
    sets_ms: list[float] = []
    startup_bytes: list[int] = []
    sets_bytes: list[int] = []
    startup_requests: list[int] = []
    sets_requests: list[int] = []
    task_routes: list[list[str]] = []
    startup_task_routes: list[list[str]] = []
    set_view_task_routes: list[list[str]] = []

    try:
        for trial_index in range(trials + 1):  # one unreported warm-up, then measured trials
            page = browser.new_page(viewport={"width": 1440, "height": 1000})
            counts = {"bytes": 0, "requests": []}

            def capture(response) -> None:
                if "/api/" not in response.url:
                    return
                counts["bytes"] += int(response.headers.get("content-length", "0"))
                counts["requests"].append(urlsplit(response.url).path + ("?" + urlsplit(response.url).query if urlsplit(response.url).query else ""))

            page.on("response", capture)
            page.add_init_script("""
                window.__benchPendingFetches = 0;
                const originalFetch = window.fetch.bind(window);
                window.fetch = (...args) => {
                  window.__benchPendingFetches += 1;
                  return originalFetch(...args).finally(() => { window.__benchPendingFetches -= 1; });
                };
            """)

            started = time.perf_counter()
            page.goto(base_url, wait_until="domcontentloaded")
            page.wait_for_function(
                f"document.querySelectorAll('#gamesList .card').length === {GAME_COUNT} || "
                f"(document.querySelector('#gamePageInfo') && document.querySelectorAll('#gamesList .card').length === {GAME_PAGE_SIZE})",
                timeout=30_000,
            )
            startup_elapsed_ms = (time.perf_counter() - started) * 1_000
            page.wait_for_function("window.__benchPendingFetches === 0", timeout=30_000)
            page.wait_for_function(
                f"document.querySelectorAll('#setsList .card').length === {PAGE_SIZE}"
                " || document.querySelector('#setPageInfo').textContent === '0 комплектов'",
                timeout=30_000,
            )
            page.wait_for_timeout(20)
            initial_byte_count = counts["bytes"]
            initial_request_count = len(counts["requests"])
            initial_task_routes = [route for route in counts["requests"] if "/api/tasks" in route]

            sets_started = time.perf_counter()
            page.locator('[data-tab="sets"]').click()
            page.wait_for_function(
                f"document.querySelector('#setsPage').classList.contains('active') && "
                f"document.querySelectorAll('#setsList .card').length === {PAGE_SIZE}",
                timeout=30_000,
            )
            sets_elapsed_ms = (time.perf_counter() - sets_started) * 1_000
            page.wait_for_function("window.__benchPendingFetches === 0", timeout=30_000)
            page.wait_for_timeout(20)
            incremental_bytes = counts["bytes"] - initial_byte_count
            incremental_requests = len(counts["requests"]) - initial_request_count
            set_task_routes = [route for route in counts["requests"][initial_request_count:] if "/api/tasks" in route]
            routes = [route for route in counts["requests"] if "/api/tasks" in route]
            if trial_index > 0:
                startup_ms.append(startup_elapsed_ms)
                startup_bytes.append(initial_byte_count)
                startup_requests.append(initial_request_count)
                sets_ms.append(sets_elapsed_ms)
                sets_bytes.append(incremental_bytes)
                sets_requests.append(incremental_requests)
                task_routes.append(routes)
                startup_task_routes.append(initial_task_routes)
                set_view_task_routes.append(set_task_routes)
            page.close()
    finally:
        server.shutdown()
        server.server_close()
        thread.join(timeout=2)

    journey_bytes = [startup + selected for startup, selected in zip(startup_bytes, sets_bytes)]
    journey_requests = [startup + selected for startup, selected in zip(startup_requests, sets_requests)]
    journey_render_ms = [startup + selected for startup, selected in zip(startup_ms, sets_ms)]
    return {
        "revision": full_sha(revision),
        "startup": {
            "medianRenderMs": median(startup_ms),
            "medianApiResponseBytes": int(statistics.median(startup_bytes)),
            "medianApiRequests": int(statistics.median(startup_requests)),
            "trialRenderMs": [round(value, 2) for value in startup_ms],
            "trialApiResponseBytes": startup_bytes,
        },
        "openSelectedGameSets": {
            "medianRenderMs": median(sets_ms),
            "medianApiResponseBytes": int(statistics.median(sets_bytes)),
            "medianApiRequests": int(statistics.median(sets_requests)),
            "trialRenderMs": [round(value, 2) for value in sets_ms],
            "trialApiResponseBytes": sets_bytes,
        },
        "throughSelectedGameSets": {
            "medianRenderMs": median(journey_render_ms),
            "medianApiResponseBytes": int(statistics.median(journey_bytes)),
            "medianApiRequests": int(statistics.median(journey_requests)),
            "trialRenderMs": [round(value, 2) for value in journey_render_ms],
            "trialApiResponseBytes": journey_bytes,
        },
        "startupTaskRoutesByTrial": startup_task_routes,
        "selectedGameTaskRoutesByTrial": set_view_task_routes,
        "taskRoutesByTrial": task_routes,
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", default=DEFAULT_BASELINE, help="Git revision of the unscoped implementation")
    parser.add_argument("--candidate", default="HEAD", help="Git revision to benchmark; use WORKTREE for uncommitted files")
    parser.add_argument("--trials", type=int, default=3)
    parser.add_argument("--output", type=Path, help="Optional JSON report path")
    args = parser.parse_args()
    if args.trials < 1:
        parser.error("--trials must be at least 1")

    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(headless=True)
        report = {
            "recordedAtUtc": datetime.now(timezone.utc).isoformat(timespec="seconds"),
            "method": "Playwright Chromium; synthetic local JSON API fixture; Content-Length sum for /api responses; render time from navigation start to the full legacy 50-game list or candidate 20-game page, and from selected-game tab click to 20 visible form-set cards; one warm-up trial is discarded.",
            "fixture": {
                "games": GAME_COUNT,
                "gamePageSize": GAME_PAGE_SIZE,
                "tasks": GAME_COUNT * TASKS_PER_GAME,
                "selectedGameTasks": TASKS_PER_GAME,
                "formSetsInSelectedGame": SETS_PER_GAME,
                "formsPerSet": FORMS_PER_SET,
                "formSetsPerPage": PAGE_SIZE,
                "apiLatencyMsPerResponse": FIXTURE_LATENCY_MS,
            },
            "environment": {
                "python": platform.python_version(),
                "platform": platform.platform(),
                "chromium": browser.version,
                "trials": args.trials,
                "warmupTrials": 1,
            },
            "baseline": run_revision(browser, args.baseline, args.trials),
            "candidate": run_revision(browser, args.candidate, args.trials),
            "note": "Synthetic browser benchmark only; it excludes PostgreSQL, real API/network latency, and production hardware. API response bytes are uncompressed JSON body sizes as served by the fixture.",
        }
        browser.close()

    candidate_startup_routes = report["candidate"]["startupTaskRoutesByTrial"]
    candidate_selected_routes = report["candidate"]["selectedGameTaskRoutesByTrial"]
    if any(candidate_startup_routes):
        raise RuntimeError("Candidate refresh unexpectedly fetched tasks before a task/set view was opened.")
    if any(len(routes) != 1 or "?gameId=" not in routes[0] for routes in candidate_selected_routes):
        raise RuntimeError("Opening the selected game's sets must fetch exactly one game-scoped task list.")

    baseline_bytes = report["baseline"]["startup"]["medianApiResponseBytes"]
    candidate_bytes = report["candidate"]["startup"]["medianApiResponseBytes"]
    report["startupApiBytesReductionPercent"] = round((baseline_bytes - candidate_bytes) / baseline_bytes * 100, 2) if baseline_bytes else None
    baseline_journey = report["baseline"]["throughSelectedGameSets"]["medianApiResponseBytes"]
    candidate_journey = report["candidate"]["throughSelectedGameSets"]["medianApiResponseBytes"]
    report["throughSelectedGameSetsApiBytesReductionPercent"] = round(
        (baseline_journey - candidate_journey) / baseline_journey * 100, 2
    ) if baseline_journey else None
    rendered = json.dumps(report, ensure_ascii=False, indent=2) + "\n"
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(rendered, encoding="utf-8")
    print(rendered, end="")


if __name__ == "__main__":
    main()
