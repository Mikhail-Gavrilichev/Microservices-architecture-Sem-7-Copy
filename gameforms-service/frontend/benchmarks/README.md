# Repeatable GameForms task-loading benchmark

This is an optional browser benchmark, not an application dependency. It serves the selected frontend revision plus a deterministic local JSON fixture; it does not start PostgreSQL or Docker.

## Re-run

From the repository root, with Python 3, Playwright, and its Chromium browser installed:

```bash
python3 gameforms-service/frontend/benchmarks/benchmark_task_loading.py \
  --baseline fe9e7e913dbbf2bff4427e543d18c7966c909be5 \
  --candidate 2a23d891d002a73e4323fe49e3e01dcac3cff1e5 \
  --trials 3 \
  --output gameforms-service/frontend/benchmarks/benchmark-results.json
```

If Playwright is not installed in the environment, install it as a developer tool (no project package files change):

```bash
python3 -m pip install playwright
python3 -m playwright install chromium
```

One warm-up trial is discarded. For each measured trial the script records:

- startup render time until the visible Games list is complete (legacy full list vs. the new 20-game page);
- uncompressed JSON body bytes and request count for all API responses during startup;
- render time and incremental API response bytes when opening the selected game's Forms page;
- every task-list route, so the benchmark fails if startup downloads tasks or the selected-game view makes an unscoped task request.

The fixture is fixed at 50 games, 2,500 tasks, 500 form sets in the selected game, five forms per set, and 5 ms synthetic response latency. Byte counts come from the actual `Content-Length` of each local fixture response. Render times are environment-specific and must not be presented as production/PostgreSQL measurements.

`benchmark-results.json` stores the baseline and candidate commit SHAs, raw per-trial values, medians, browser/platform, fixture description, and percentage response-size reduction. Re-run the command after changing the frontend or benchmark fixture; do not copy measurements from another revision.
