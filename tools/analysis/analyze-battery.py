"""Correlate raw D0 fields with independent battery-query responses; no device access."""
import json
from pathlib import Path
import re
import sys
p=Path(sys.argv[1])
rows=[]
for line in p.read_text(encoding='utf-8-sig').splitlines():
    if line.startswith('#') or line.startswith('elapsed_ms'): continue
    ms,kind,phase,data=line.split('\t',3)
    rows.append(dict(ms=float(ms),kind=kind,phase=int(phase),data=data))
if not any(r['kind']=='end' for r in rows): raise SystemExit('Capture not finalized')
queries=[];events=[];transmissions=[];phases={};errors=[]
for r in rows:
    if r['kind']=='phase': phases[r['phase']]=r
    if r['kind']=='query_tx': transmissions.append(r['ms'])
    if r['kind']=='capture_error': errors.append(r)
    if r['kind']=='query_match':
        fields={k:int(v) for k,v in re.findall(r'(\w+)=(\d+)',r['data'])}
        queries.append(dict(ms=r['ms'],phase=r['phase'],**fields))
    if r['kind']=='report_rx':
        raw=bytes.fromhex(r['data']);body=raw[1:]
        if len(body)==64 and raw[0]==0 and body[:2]==bytes.fromhex('aa fa') and body[2] in (0xa5,0xae) and body[8]==0xd0:
            events.append(dict(ms=r['ms'],phase=r['phase'],envelope=hex(body[2]),candidate_percent=body[9],candidate_charge=body[10],payload=body.hex(' ')))
for e in events:
    prior=[q for q in queries if q['ms']<=e['ms'] and q['phase']==e['phase']]
    after=[q for q in queries if q['ms']>=e['ms'] and q['phase']==e['phase']]
    nearby=prior[-1:]+after[:1]
    e['same_phase_neighbors']=nearby
    e['matches_any_neighbor']=any((e['candidate_percent'],e['candidate_charge'])==(q['percent'],q['charging']) for q in nearby)
    e['query_silent_phase_window']=e['phase'] in phases and e['ms']-phases[e['phase']]['ms']<10000
    tx=[t for t in transmissions if t<=e['ms']]
    e['ms_since_last_query_tx']=e['ms']-tx[-1] if tx else None
summary={'source':str(p),'end':[r for r in rows if r['kind']=='end'][-1],
         'phases':phases,'battery_queries':queries,'d0_events':events,'errors':errors,
         'observed_query_states':sorted(set((q['percent'],q['charging']) for q in queries)),
         'observed_event_states':sorted(set((e['candidate_percent'],e['candidate_charge']) for e in events)),
         'matched_events':sum(e['matches_any_neighbor'] for e in events),
         'limits':['Phase markers are instructions, not independent measurements of dock contact.',
                   'A query match corroborates device-reported percentage, not electrochemical state of charge.',
                   'Same-phase neighbors may straddle a transition; review timestamps rather than declaring every difference a failure.']}
p.with_suffix('.summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
print(json.dumps(summary,indent=2))
