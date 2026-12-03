// Recreates the named graphs saved by scripts/snapshot.sh (arango-graphs.json) on top of restored collections.
// arangosh --javascript.execute remote/arango-graphs.js -- /tmp/arango-graphs.json
var fs = require("fs"), graphs = require("@arangodb/general-graph");
var defs = JSON.parse(fs.read(ARGUMENTS[0]));
defs.forEach(function (g) {
  if (graphs._exists(g.name)) { print("graph " + g.name + ": exists"); return; }
  graphs._create(g.name, g.edgeDefinitions, g.orphanCollections);
  print("graph " + g.name + ": created (" + g.edgeDefinitions.length + " edge definitions)");
});
