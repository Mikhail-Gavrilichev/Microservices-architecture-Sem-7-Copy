"""Smoke scenario against isolated benchmark API ports (run after benchmark.py)."""
import base64
import http.client
import json
from pathlib import Path
import subprocess

OUT = Path(__file__).parent
steps = []

def call(port, method, path, body=None, content_type='application/json'):
    conn = http.client.HTTPConnection('127.0.0.1', port, timeout=30)
    if body is not None and not isinstance(body, bytes): body = json.dumps(body).encode()
    conn.request(method, path, body=body, headers={'X-Organizer-Key':'bench-secret','Content-Type':content_type})
    response = conn.getresponse()
    data = response.read()
    steps.append(dict(port=port,method=method,path=path,status=response.status))
    assert 200 <= response.status < 300, (response.status,data)
    conn.close()
    if response.getheader('Content-Type','').startswith('application/json'): return json.loads(data)
    return data

# Avoid explicit-ID benchmark fixtures colliding with identity sequences.
subprocess.run(['psql','-X','-h','127.0.0.1','-U','postgres','-d','bench_gameforms','-v','ON_ERROR_STOP=1','-c',
    'SELECT setval(pg_get_serial_sequence(\'"Games"\',\'Id\'),(SELECT max("Id") FROM "Games"));'],check=True,capture_output=True)
game = call(8080,'POST','/api/games',dict(name='E2E',description=''))['id']
call(8080,'POST',f'/api/games/{game}/publish',{})
task = call(8080,'POST','/api/tasks',dict(gameId=game,title='Task',condition='6*7?',correctAnswer='42',points=7))['id']
call(8080,'POST',f'/api/tasks/{task}/publish',{})
set_id = call(8080,'POST','/api/formsets/generate',dict(gameId=game,teamIds=['e2e-team']))[0]['id']
form = call(8080,'POST','/api/forms',dict(formSetId=set_id,taskId=task))['id']
for action in ['prepare','print','issue']: call(8080,'POST',f'/api/formsets/{set_id}/{action}',{})
# A form id may overlap the synthetic checking fixture: remove only that benchmark row.
subprocess.run(['psql','-X','-h','127.0.0.1','-U','postgres','-d','bench_checking','-v','ON_ERROR_STOP=1','-c',
    f'DELETE FROM "Submissions" WHERE "FormId"={form};'],check=True,capture_output=True)
payload = dict(teamId='e2e-team',gameId=game,formId=form,taskId=task,answer='42')
submission = call(8090,'POST','/api/submissions',payload)['id']
assert call(8090,'POST','/api/submissions',payload)['id'] == submission
for old in call(8090,'GET','/api/judges'):
    call(8090,'PUT',f'/api/judges/{old["id"]}/availability',dict(isAvailable=False))
judge = call(8090,'POST','/api/judges',dict(name='E2E judge',role='Judge',isAvailable=True))['id']
png = base64.b64decode('iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAAGUlEQVR4nGNkYPjPQApgIkn1qIZRDUNKAwA+MAEfWiW9ygAAAABJRU5ErkJggg==')
boundary='E2EBoundary'
body=(f'--{boundary}\r\nContent-Disposition: form-data; name="photoFormId"\r\n\r\n{form}\r\n'
      f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="photo.png"\r\nContent-Type: image/png\r\n\r\n').encode()+png+f'\r\n--{boundary}--\r\n'.encode()
upload=call(8090,'POST',f'/api/submissions/{submission}/photo',body,'multipart/form-data; boundary='+boundary)
version=upload['photoPath']
assert call(8090,'GET',f'/api/submissions/{submission}/photo?version={version}') == png
call(8090,'POST',f'/api/submissions/{submission}/validate-photo',dict(photoVersion=version,isPhotoReadable=True,isAnswerVisible=True))
checks=call(8090,'GET',f'/api/judges/{judge}/checks')
check=next(c['id'] for c in checks if c['submissionId']==submission)
call(8090,'POST',f'/api/checks/{check}/accept',dict(judgeId=judge))
result=call(8090,'POST',f'/api/checks/{check}/complete',dict(judgeId=judge,isCorrect=True,comment='E2E'))
assert result['pointsAwarded']==7
assert call(8090,'GET',f'/api/results/{result["id"]}')['pointsAwarded']==7
(OUT/'e2e-results.json').write_text(json.dumps(dict(steps=steps,submission=submission,photoVersion=version,result=result),indent=2)+'\n')
print('PASS',submission,version,result)
