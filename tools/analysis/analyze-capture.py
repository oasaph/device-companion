"""Summarize one completed passive capture without sending device commands."""
import collections
import json
from pathlib import Path
import re
import sys

path = Path(sys.argv[1])
lines = path.read_text(encoding='utf-8-sig').splitlines()
phases = {}
buttons = collections.Counter()
wheel = []
vendors = []
motion = collections.defaultdict(lambda: {'reports': 0, 'dx': 0, 'dy': 0})
errors = []
end = None
focus = []
background = any('background INPUTSINK' in line for line in lines if line.startswith('#'))
for line in lines:
    if line.startswith('#') or line.startswith('elapsed_ms'):
        continue
    parts = line.split('\t', 3)
    if len(parts) != 4:
        errors.append({'parse_error': line})
        continue
    stamp, kind, phase, data = parts
    stamp, phase = float(stamp), int(phase)
    if kind == 'phase':
        phases[phase] = {'at_ms': stamp, 'instruction': data}
    elif kind == 'focus':
        focus.append({'at_ms': stamp, 'phase': phase, 'state': data})
    elif kind == 'vendor':
        raw = bytes.fromhex(data)
        body = raw[1:] if raw and raw[0] == 0 else raw
        row = {'at_ms': stamp, 'phase': phase, 'windows_report': data, 'payload_length': len(body)}
        if len(body) >= 11 and body[:3] == bytes.fromhex('aa fa ae'):
            row['notification_subtype'] = hex(body[8])
            if body[8] == 0x10 and 1 <= body[9] <= 6:
                row['dpi_stage'] = body[9]
                row['candidate_polling_code'] = body[10]
            elif body[8] == 0xd0:
                row['interpretation'] = f'Non-DPI notification; byte9={body[9]}, byte10={body[10]}. Battery/charge interpretation is a hypothesis only.'
        vendors.append(row)
    elif kind == 'mouse':
        values = dict(re.findall(r'(\w+)=(-?[0-9A-F]+)', data))
        flags = int(values['buttons'], 16)
        names = {1: 'left_down', 2: 'left_up', 4: 'right_down', 8: 'right_up',
                 16: 'middle_down', 32: 'middle_up', 64: 'back_down', 128: 'back_up',
                 256: 'forward_down', 512: 'forward_up'}
        for bit, name in names.items():
            if flags & bit:
                buttons[f'{phase}:{name}'] += 1
        if flags & (1024 | 2048):
            wheel.append({'at_ms': stamp, 'phase': phase, 'axis': 'vertical' if flags & 1024 else 'horizontal', 'delta': int(values['wheel'])})
        dx, dy = int(values['dx']), int(values['dy'])
        if dx or dy:
            motion[phase]['reports'] += 1
            motion[phase]['dx'] += dx
            motion[phase]['dy'] += dy
    elif kind.endswith('error'):
        errors.append({'at_ms': stamp, 'phase': phase, 'kind': kind, 'message': data})
    elif kind == 'end':
        end = {'at_ms': stamp, 'summary': data}

result = {'source': str(path), 'complete_marker': end, 'phases': phases,
          'button_edges_by_phase': dict(buttons), 'wheel_events': wheel,
          'motion_by_phase': dict(motion), 'vendor_reports': vendors, 'errors': errors,
          'focus_markers': focus,
          'limits': [('Raw Input used background INPUTSINK' if background else 'Raw Input was foreground-only') + ' and receiver VID/PID filtering.',
                     'Vendor channel captured interface 2 only; other vendor interfaces were not opened.',
                     'Host timestamps are not sensor/RF latency measurements.',
                     'Candidate notification fields require correlation with physical actions.']}
if end is None:
    raise SystemExit('No completion marker; refusing to describe this capture as finished.')
output = path.with_suffix('.summary.json')
output.write_text(json.dumps(result, indent=2), encoding='utf-8')
print(json.dumps(result, indent=2))
