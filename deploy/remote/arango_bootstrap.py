"""Create the local ValuePulse ArangoDB database from arango-schema.json (collections, graph). Idempotent."""
import json, base64, os, urllib.request, urllib.error
pw = os.environ.get('ARANGO_ROOT_PASSWORD') or [l.split('=', 1)[1].strip() for l in open(os.path.join(os.path.dirname(__file__), '..', '.env.services')) if l.startswith('ARANGO_ROOT_PASSWORD=')][0]
URL = os.environ.get('ARANGO_URL', 'http://127.0.0.1:8529')
H = {'Authorization': 'Basic ' + base64.b64encode(f'root:{pw}'.encode()).decode(), 'Content-Type': 'application/json'}
def call(method, path, body=None):
    req = urllib.request.Request(URL + path, data=json.dumps(body).encode() if body is not None else None, headers=H, method=method)
    try: return json.load(urllib.request.urlopen(req, timeout=30))
    except urllib.error.HTTPError as e: return json.loads(e.read() or b'{}')
schema = json.load(open(os.path.join(os.path.dirname(__file__), 'arango-schema.json')))
r = call('POST', '/_api/database', {'name': 'ValuePulse'}); print('database:', 'created' if r.get('result') else r.get('errorMessage'))
made = 0
for c in schema['collections']:
    r = call('POST', '/_db/ValuePulse/_api/collection', {'name': c['name'], 'type': c['type']})
    made += 1 if not r.get('error') else 0
print('collections created:', made, 'of', len(schema['collections']))
for g in schema['graphs']:
    r = call('POST', '/_db/ValuePulse/_api/gharial', {'name': g['_key'], 'edgeDefinitions': g['edgeDefinitions'], 'orphanCollections': g.get('orphanCollections', [])})
    print('graph', g['_key'], 'created' if not r.get('error') else r.get('errorMessage'))
