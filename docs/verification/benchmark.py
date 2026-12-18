"""Run against the isolated migrated bench_gameforms/bench_checking databases only.
API processes must log EF commands to /home/user/bench-gf.log and bench-check.log.
No third-party Python dependencies. Destructive ONLY for these named benchmark databases.
"""
import http.client
import json
import math
from pathlib import Path
import re
import statistics
import subprocess
import time

OUT = Path(__file__).parent

def sql(database, statement):
    return subprocess.check_output(['psql', '-X', '-h', '127.0.0.1', '-U', 'postgres',
        '-d', database, '-v', 'ON_ERROR_STOP=1', '-At', '-c', statement], text=True)

def seed(n):
    sql('bench_gameforms', f'''
    TRUNCATE "Forms", "FormSets", "Tasks", "Games" RESTART IDENTITY CASCADE;
    INSERT INTO "Games" ("Id","Name","Description","Rules","FormRules","Status","CreatedAt")
    SELECT i,'Game '||i,'','','','Published','2026-12-18T00:00:00Z' FROM generate_series(1,{n}) i;
    INSERT INTO "Tasks" ("GameId","Title","Condition","CorrectAnswer","Points","Status","CreatedAt")
    SELECT g,'Task '||t,repeat('condition ',20),'42',7,'Published','2026-12-18T00:00:00Z'
    FROM generate_series(1,{n}) g CROSS JOIN generate_series(1,50) t;
    INSERT INTO "FormSets" ("GameId","TeamId","Status","CreatedAt")
    SELECT g,'team-'||t,'Created','2026-12-18T00:00:00Z'
    FROM generate_series(1,{n}) g CROSS JOIN generate_series(1,50) t;
    ANALYZE;
    ''')
    sql('bench_checking', f'''
    TRUNCATE "CheckResults", "CheckRequests", "Submissions" RESTART IDENTITY CASCADE;
    INSERT INTO "Submissions" ("TeamId","GameId","GameName","FormId","TaskId","Answer",
      "TaskCondition","CorrectAnswer","Status","CreatedAt","TaskPoints","TaskPointsCaptured")
    SELECT 'team-'||i,1,'Game',i,i,'42',repeat('condition ',20),'42','Created',
      '2026-12-18T00:00:00Z',7,true FROM generate_series(1,{n*50}) i;
    ANALYZE;
    ''')

def read(conn, path):
    before = time.perf_counter()
    conn.request('GET', path, headers={'X-Organizer-Key': 'bench-secret'})
    response = conn.getresponse()
    content = response.read()
    elapsed = (time.perf_counter() - before) * 1000
    assert response.status == 200, (response.status, content)
    return elapsed, len(content)

def drain_log(path):
    last_size = -1
    stable_since = time.monotonic()
    deadline = stable_since + 30
    while time.monotonic() < deadline:
        size = Path(path).stat().st_size
        if size != last_size:
            last_size, stable_since = size, time.monotonic()
        if time.monotonic() - stable_since >= 1:
            return
        time.sleep(0.1)
    raise TimeoutError("Console SQL log did not drain")

def queries(fragment):
    pattern = r'Executed DbCommand[^\n]*\n(.*?)(?=\n(?:info|warn|fail|dbug):|\Z)'
    return ['\n'.join(line[6:] if line.startswith('      ') else line
        for line in match.splitlines()).strip() for match in re.findall(pattern, fragment, re.S)]

results = []
for n in (50, 500):
    seed(n)
    for label, port, path, logfile, database in [
        ('games',8080,'/api/games?page=1&pageSize=20','/home/user/bench-gf.log','bench_gameforms'),
        ('formsets',8080,'/api/formsets?gameId=1&page=1&pageSize=20','/home/user/bench-gf.log','bench_gameforms'),
        ('submissions',8090,'/api/submissions?page=1&pageSize=20','/home/user/bench-check.log','bench_checking')]:
        conn = http.client.HTTPConnection('127.0.0.1', port, timeout=30)
        for _ in range(3): read(conn,path)
        drain_log(logfile)  # asynchronous console flush, outside measured requests
        log = Path(logfile)
        offset = log.stat().st_size
        times, sizes = zip(*(read(conn,path) for _ in range(30)))
        drain_log(logfile)
        fragment = log.read_bytes()[offset:].decode()
        commands = queries(fragment)
        # Background recovery commands are explicitly excluded from API query counts.
        commands = [q for q in commands if '"CheckRequests"' not in q]
        unique = list(dict.fromkeys(commands))
        (OUT/f'sql-{n}-{label}.sql').write_text('\n\n'.join(unique)+'\n')
        plans=[]
        for query in unique:
            executable = re.sub(r'LIMIT @\w+', 'LIMIT 20', query)
            executable = re.sub(r'OFFSET @\w+', 'OFFSET 0', executable)
            executable = re.sub(r'@\w+', '1', executable)
            plans.append(sql(database, 'EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT) '+executable))
        (OUT/f'plan-{n}-{label}.txt').write_text('\n\n'.join(plans))
        row = dict(games=n,tasks=n*50,formsets=n*50,submissions=n*50,
            endpoint=path,samples=30,warmup=3,mean_ms=statistics.mean(times),
            p95_ms=sorted(times)[math.ceil(.95*len(times))-1],
            sql_commands=len(commands),sql_per_request=len(commands)/30,
            response_bytes=sorted(set(sizes)),durations_ms=times)
        results.append(row)
        print(json.dumps(row),flush=True)
        conn.close()
(OUT/'benchmark-results.json').write_text(json.dumps(results,indent=2)+'\n')
