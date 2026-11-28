"""Writes the briefings' phrase table (src/I76.Formats/Remix/Voice/brief.json, docs/remix-missions.md "Briefings") from the splice
work's briefing phrases (outside the repository: briefings/phrases.json and phrase-recipes.json) and, when given, the owner's ratings
of them (the review page's export). Each phrase keeps our text, its voice, its slot key, its rating and its numbers-only recipe (or
the id of the spoken line in lines.json it is). A phrase is said by default only when rated good: the owner's "good" on the page, or
a line of lines.json the owner already rated good. No audio and no transcript of any original line.

  python tools/remix-brief-table.py BRIEFINGS_DIR [RATINGS.json] [OUT.json]
"""
import json, os, sys

if len(sys.argv) < 2: sys.exit(__doc__)
BR = sys.argv[1]
RATINGS = sys.argv[2] if len(sys.argv) > 2 and sys.argv[2] != '-' else None
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = sys.argv[3] if len(sys.argv) > 3 else os.path.join(HERE, '..', 'src', 'I76.Formats', 'Remix', 'Voice', 'brief.json')
LINES = json.load(open(os.path.join(HERE, '..', 'src', 'I76.Formats', 'Remix', 'Voice', 'lines.json'), encoding='utf-8'))
known = {l['id']: l for l in LINES['lines']}

P = json.load(open(os.path.join(BR, 'phrases.json'), encoding='utf-8'))
REC = json.load(open(os.path.join(BR, 'phrase-recipes.json'), encoding='utf-8'))
rated = {}
if RATINGS:
    r = json.load(open(RATINGS, encoding='utf-8'))
    rated = {k: v['r'] for k, v in (r.get('ratings') or r).items() if isinstance(v, dict) and 'r' in v}

crcs = dict(LINES['clips'])
out = []
n = {}
for k in sorted(P):
    e = P[k]
    if e['status'] not in ('ok', 'approved'): continue      # weak (too many joins, mixed sessions) and missing ones are not kept
    v = e['voice']
    n[v] = n.get(v, 0) + 1
    ph = {'id': f'{v}-b{n[v]}', 'voice': v, 'key': e['key'], 'slot': e['slot'], 'text': e['text']}
    if e['status'] == 'approved':
        line = known.get(e['line'])
        if line is None or line['text'] not in (e['text'], ''): sys.exit(f"{k}: {e['line']} is not the same line in lines.json")
        ph |= {'rating': 'good' if line['rating'] == 'good' else 'unrated', 'line': e['line']}
    else:
        r = REC[k]
        pieces = []
        for p in r['pieces']:
            c = f"{p['game']}:{p['clip']}"
            if crcs.setdefault(c, p['crc32']) != p['crc32']: sys.exit(f'{k}: {c} with two checksums')
            q = {'game': p['game'], 'clip': p['clip'], 'start': p['start'], 'end': p['end'], 'at': p['at'], 'gain_db': p['gain_db'],
                 'fade_in': p['fade_in'], 'fade_out': p['fade_out']}
            for o in ('tilt_db', 'stretch', 'match'):
                if p.get(o): q[o] = p[o]
            pieces.append(q)
        ph |= {'rating': {'good': 'good', 'okay': 'okay', 'bad': 'bad'}.get(rated.get(k), 'unrated'),
               'nitro': any(p['game'] == 'nitro' for p in pieces), 'total': r['total_samples'], 'gain': r['out_gain'], 'pieces': pieces}
    out.append(ph)
doc = {'about': 'Roguetrip briefing phrases (docs/remix-missions.md "Briefings"): our text, the speaker, the slot of the briefing grammar '
                "it fills, its rating, and a numbers-only recipe of cuts of the player's own clips (or the id of the spoken line it is). "
                'Said by default only when rated good. Written by tools/remix-brief-table.py.',
       'clips': {c: crcs[c] for c in sorted(crcs) if c not in LINES['clips']}, 'phrases': out}
with open(OUT, 'w', encoding='utf-8', newline='\n') as f:
    json.dump(doc, f, indent=1)
    f.write('\n')
print(len(out), 'phrases;', sum(p['rating'] == 'good' for p in out), 'good;', len(doc['clips']), 'new clips; wrote', os.path.normpath(OUT))
