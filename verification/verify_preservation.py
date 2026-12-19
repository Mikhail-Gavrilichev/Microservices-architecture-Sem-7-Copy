#!/usr/bin/env python3
"""Verify that the game-lock change preserves implementation 1 outside its target methods."""
import json
import subprocess
import sys
from pathlib import Path

BASELINE = "44b77dd51abbec5fffea9ba4db50b303d7d57d71"
EXPECTED_CHANGES = {
    "gameforms-service/GameFormsService/Controllers/GamesController.cs",
    "gameforms-service/GameFormsService/Services/WorkflowService.cs",
    "gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.GameLockFailures.cs",
    "gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.GameLocks.cs",
}
MODIFIED_BASELINE_FILES = {
    "gameforms-service/GameFormsService/Controllers/GamesController.cs",
    "gameforms-service/GameFormsService/Services/WorkflowService.cs",
}

repo = Path(sys.argv[1] if len(sys.argv) > 1 else ".").resolve()
output = Path(sys.argv[2]) if len(sys.argv) > 2 else None

def git(*args: str) -> bytes:
    return subprocess.check_output(["git", "-C", str(repo), *args])

def text(path: str) -> str:
    return (repo / path).read_text(encoding="utf-8")

def baseline_text(path: str) -> str:
    return git("show", f"{BASELINE}:{path}").decode("utf-8")

def method_block(source: str, signature: str) -> str:
    start = source.index(signature)
    opening = source.index("{", start)
    depth = 0
    for index in range(opening, len(source)):
        if source[index] == "{":
            depth += 1
        elif source[index] == "}":
            depth -= 1
            if depth == 0:
                return source[start:index + 1]
    raise AssertionError(f"Unclosed method: {signature}")

baseline_paths = [p.decode() for p in git("ls-tree", "-r", "--name-only", "-z", BASELINE).split(b"\0") if p]
changed_tracked = {p.decode() for p in git("diff", "--name-only", "-z", BASELINE, "--").split(b"\0") if p}
untracked = {p.decode() for p in git("ls-files", "--others", "--exclude-standard", "-z").split(b"\0") if p}
actual_changes = changed_tracked | untracked

unchanged = []
different = []
for path in baseline_paths:
    if path in MODIFIED_BASELINE_FILES:
        continue
    if not (repo / path).is_file() or git("show", f"{BASELINE}:{path}") != (repo / path).read_bytes():
        different.append(path)
    else:
        unchanged.append(path)

workflow_path = "gameforms-service/GameFormsService/Services/WorkflowService.cs"
controller_path = "gameforms-service/GameFormsService/Controllers/GamesController.cs"
workflow_methods = [
    "public async Task<Game> CreateGame(",
    "public async Task<GameTask> CreateTask(",
    "public async Task<GameTask> EditTask(",
    "public async Task<GameTask> ChangeAnswer(",
    "public async Task<GameTask> PublishTask(",
    "public async Task<GameTask> UnpublishTask(",
    "public async Task<List<FormSet>> GenerateSets(",
    "public async Task<Form> CreateForm(",
    "public async Task DeleteForm(",
    "public async Task<Form> PrepareForm(",
    "public async Task<Form> PrintForm(",
    "public async Task<FormSet> PrepareSet(",
    "public async Task<FormSet> PrintSet(",
    "public async Task<FormSet> IssueSet(",
]
controller_methods = [
    "public async Task<IActionResult> Create(",
    "public async Task<IActionResult> List(",
    "public async Task<IActionResult> Get(",
]
method_comparisons = {}
for path, signatures in ((workflow_path, workflow_methods), (controller_path, controller_methods)):
    before = baseline_text(path)
    after = text(path)
    for signature in signatures:
        name = signature.split("(", 1)[0].split()[-1]
        key = f"{path}:{name}"
        method_comparisons[key] = method_block(before, signature) == method_block(after, signature)

required_patterns = {
    "games pagination uses long and range check": (controller_path, [
        "var offset = ((long)currentPage - 1) * currentPageSize;",
        "offset >= totalCount || offset > int.MaxValue",
        "Skip((int)offset)",
    ]),
    "form-set pagination uses long and range check": (
        "gameforms-service/GameFormsService/Controllers/FormSetsController.cs", [
            "var offset = ((long)currentPage - 1) * currentPageSize;",
            "offset >= totalCount || offset > int.MaxValue",
        ]),
    "submission pagination uses long and range check": (
        "checking-service/CheckingService/Controllers/SubmissionsController.cs", [
            "var offset = ((long)currentPage - 1) * currentPageSize;",
            "offset >= totalCount || offset > int.MaxValue",
        ]),
    "forms HTTP timeout and cancellation": (
        "checking-service/CheckingService/Controllers/SubmissionsController.cs", [
            "GameFormsTimeoutSeconds",
            "CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)",
            "CancellationToken cancellationToken",
        ]),
    "forms client propagates cancellation": (
        "checking-service/CheckingService/Services/GameFormsClient.cs", [
            "GetFromJsonAsync<T>(path, cancellationToken)",
            "Read<TaskReference>($\"/api/tasks/{taskId}\", cancellationToken)",
        ]),
    "workflow saves with cancellation": (
        "checking-service/CheckingService/Services/CheckingWorkflow.cs", [
            "await db.SaveChangesAsync(cancellationToken);",
        ]),
    "Keys mode and team ownership": (
        "checking-service/CheckingService/Security/RequireTeamAttribute.cs", [
            "TeamAuthentication:Mode",
            "TeamAuthentication:Keys",
            "s.Id == id && s.TeamId == team",
            "http.RequestAborted",
        ]),
    "photo validation and safe paths": (
        "checking-service/CheckingService/Services/PhotoStorage.cs", [
            "MaxPixels = 25_000_000",
            "SKCodec.Create(stream)",
            "Path.GetFileName(filename)",
        ]),
    "existing task and form-set locks": (workflow_path, [
        "private Task<GameTask?> LockTask(int id)",
        "private Task<FormSet?> LockFormSet(int id)",
        "IsolationLevel.Serializable",
    ]),
}
pattern_results = {}
for name, (path, patterns) in required_patterns.items():
    source = text(path)
    pattern_results[name] = all(pattern in source for pattern in patterns)

split_files = [
    "checking-service/CheckingService/Services/CheckingWorkflow.Jury.cs",
    "checking-service/CheckingService.Tests/PaginationTests.cs",
    "checking-service/CheckingService.Tests/ProviderBudgetTests.cs",
    "checking-service/CheckingService.Tests/TeamAuthorizationTests.cs",
    "checking-service/frontend/checking.js",
    "checking-service/frontend/events.js",
    "checking-service/frontend/participants.js",
    "gameforms-service/frontend/events.js",
    "gameforms-service/frontend/views.js",
    "gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.Lifecycle.cs",
    "gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.Pagination.cs",
]
split_results = {path: path in unchanged for path in split_files}

checks = {
    "exact_changed_path_set": actual_changes == EXPECTED_CHANGES,
    "all_other_baseline_files_byte_identical": not different,
    "all_untargeted_method_blocks_byte_identical": all(method_comparisons.values()),
    "required_fix_patterns_present": all(pattern_results.values()),
    "split_files_preserved_byte_identical": all(split_results.values()),
}
result = {
    "baseline": BASELINE,
    "baseline_tracked_files": len(baseline_paths),
    "unchanged_baseline_files_byte_identical": len(unchanged),
    "actual_changes": sorted(actual_changes),
    "unexpected_changed_paths": sorted(actual_changes ^ EXPECTED_CHANGES),
    "unexpected_different_baseline_files": different,
    "method_comparisons": method_comparisons,
    "required_patterns": pattern_results,
    "split_files": split_results,
    "checks": checks,
    "success": all(checks.values()),
}
rendered = json.dumps(result, ensure_ascii=False, indent=2) + "\n"
if output:
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(rendered, encoding="utf-8")
print(rendered, end="")
if not result["success"]:
    raise SystemExit(1)
