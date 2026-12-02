"""Offline online-status experiment summary; no device access."""
import collections
import json
from pathlib import Path
import sys
p=Path(sys.argv[1]);rows=[]
for line in p.read_text(encoding='utf-8-sig').splitlines():
    if line.startswith('#') or line.startswith('elapsed_ms'):continue
    ms,kind,phase,data=line.split('\t',3)
    rows.append({'ms':float(ms),'kind':kind,'phase':int(phase),'data':data})
end=next((r for r in reversed(rows) if r['kind']=='end'),None)
if not end:raise SystemExit('Capture not finalized')
phases={r['phase']:r for r in rows if r['kind']=='phase'}
reports=[]
for r in rows:
    if r['kind']!='report_rx':continue
    raw=bytes.fromhex(r['data']);body=raw[1:] if len(raw)==65 and raw[0]==0 else raw
    if len(body)!=64:continue
    reports.append({'ms':r['ms'],'phase':r['phase'],'command':hex(body[1]),'byte8':body[8],
                    'byte9':body[9],'payload':body.hex(' '),'additive_check':body[3]==(sum(body[4:])&255)})
summary={'source':str(p),'end':end,'phases':phases,'reports':reports,
         'timeouts':[r for r in rows if r['kind']=='query_timeout'],
         'errors':[r for r in rows if r['kind'].endswith('error')],
         'matches':[r for r in rows if r['kind']=='query_match'],
         'limits':['Physical power state is user-controlled per prompts; exact switch time not instrumented.',
                   'A timeout is not proof of an offline value; delayed same-command replies cannot be uniquely attributed across reconnects.',
                   'Do not apply vendor byte8==2 meaning without captured phase correlation.']}
p.with_suffix('.summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
for phase in phases:
    observed=[r for r in reports if r['phase']==phase]
    print('PHASE',phase,phases[phase]['data'])
    print('ED byte8 counts',dict(collections.Counter(r['byte8'] for r in observed if r['command']=='0xed')))
    print('Battery tuples',dict(collections.Counter((r['byte8'],r['byte9']) for r in observed if r['command']=='0x30')))
    print('Timeouts',sum(r['phase']==phase for r in summary['timeouts']))
print('Errors',summary['errors']);print('End',end)
