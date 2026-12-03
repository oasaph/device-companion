"""Offline IF-603 byte audit; does not open a device or execute vendor code."""
from pathlib import Path
import collections
import hashlib
import json
import os

root=Path(__file__).resolve().parents[2]
records=[]
def add(source,location,data):
    raw=bytes.fromhex(data)
    if len(raw)==65 and raw[0]==0: raw=raw[1:]
    if len(raw)!=64: return
    records.append({'source':source,'location':location,'payload':raw.hex(' '),
                    'command':f'{raw[1]:02x}','envelope':f'{raw[2]:02x}',
                    'byte3':raw[3],'sum_bytes4_63_mod256':sum(raw[4:])&255,
                    'sum_matches':raw[3]==(sum(raw[4:])&255)})
for path in sorted((root/'captures').glob('*.tsv')):
    for number,line in enumerate(path.read_text(encoding='utf-8-sig').splitlines(),1):
        fields=line.split('\t',3)
        if len(fields)==4 and fields[1] in ('vendor','report_rx'): add(str(path.relative_to(root)),number,fields[3])
for name in ['discovery-reads.json','discovery-keys-variant.json','mouse-evidence.json']:
    raw=(root/'research'/name).read_bytes()
    obj=json.loads(raw.decode('utf-16' if raw[:2] in (b'\xff\xfe',b'\xfe\xff') else 'utf-8-sig'))
    for q in obj.get('queries',[obj]):
        value=q.get('response_payload',q.get('response_windows_buffer'))
        if value: add(name,q.get('name','query'),value)
backups=Path(os.environ['LOCALAPPDATA'])/'DeviceCompanion'/'backups'
# Predecessor backups stay readable until the migration copies them into the new root.
if not backups.is_dir(): backups=Path(os.environ['LOCALAPPDATA'])/'HrebosCompanion'/'backups'
for path in sorted(backups.glob('*.txt')):
    for line in path.read_text(encoding='utf-8-sig').splitlines():
        if line.startswith('Payload: '): add('backup:'+path.name,'Payload',line[9:])
groups=[]
for command in sorted(set(r['command'] for r in records)):
    rows=[r for r in records if r['command']==command]
    groups.append({'command':command,'observations':len(rows),'unique_payloads':len(set(r['payload'] for r in rows)),
                   'additive_matches':sum(r['sum_matches'] for r in rows)})
settings=[bytes.fromhex(r['payload']) for r in records if r['command']=='0e']
variation=[{'offset':i,'values':sorted(set(p[i] for p in settings))} for i in range(64)]
source=(root/'research/ksnake-page-response.txt').read_text(encoding='utf-8').split('\n---\n\n',1)[1]
needles=[('transport','async hid_write',450),('online-query','async getDeviceOnline',230),
         ('notifications','addListeners(){',700),('config-reader','async getMouseConfigInfo',1250),
         ('config-writer','async setMouseConfigData',850),('sensor-bit-bindings','isChecked:(1&u)',430),
         ('sensor-mutator','changeSensorFlag',320),('sleep-options','Y=e=>{let t=1',300)]
snippets=[]
for label,needle,length in needles:
    index=source.find(needle)
    if index<0: raise ValueError('Missing source locator: '+needle)
    snippets.append({'label':label,'character_start':index,'character_end':min(len(source),index+length),'text':source[index:index+length]})
result={'scope':'Offline existing captures, pre-write backups and shipped vendor source; no hardware requests/writes',
        'offset_convention':'64-byte payload, excludes Windows leading report ID',
        'groups':groups,'observations':records,'settings_unique_count':len(set(settings)), 'settings_byte_variation':variation,
        'vendor_source':{'url':'https://x1a11.yjx2012.com/_next/static/chunks/app/page-8b304dfc1e30859a.js',
                         'sha256':hashlib.sha256(source.encode()).hexdigest(),'utf8_bytes':len(source.encode()),'snippets':snippets},
        'limitations':['Repeated captures are counted as observations, not independent device variants.',
                       'Zero tails prevent identifying exact checksum endpoint from the sum alone.',
                       'Battery query replies are explicit checksum exceptions; no universal write checksum inferred.',
                       'Source labels describe K-snake X11, not established IF-603 sensor behavior.']}
(root/'research/undecoded-byte-evidence.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
print(json.dumps({'groups':groups,'settings_unique_count':len(set(settings)),
                  'varying_settings_bytes':[v for v in variation if len(v['values'])>1],
                  'vendor_sha256':result['vendor_source']['sha256']},indent=2))
