# Import project manifests: model descriptions, tests and lineage

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/116

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the toxicology connection: Import project manifest
2. Choose the manifest and run results, then Preview
3. Apply the import
4. Molecule table page: columns, tags, lineage and test badges, each with its origin
5. Bond table page: script and instruction text shown as plain text
6. Upload the same files again: update in place, no duplicates
7. Upload a changed project with one model removed: it is listed as no longer in the project
8. Refused files: too large, not JSON, wrong shape; nothing is stored
9. Remove the import: its badges are gone from the table pages

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-import-project-manifests-model-descriptions-test-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-import-project-manifests-model-descriptions-test-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-connection-import.png](after/01-connection-import.png)
![02-preview.png](after/02-preview.png)
![03-applied.png](after/03-applied.png)
![04-table-molecule.png](after/04-table-molecule.png)
![05-table-bond.png](after/05-table-bond.png)
![06-reimport.png](after/06-reimport.png)
![07-stale.png](after/07-stale.png)
![08-refused-broken.png](after/08-refused-broken.png)
![08-refused-huge.png](after/08-refused-huge.png)
![08-refused-other.png](after/08-refused-other.png)
![09-removed.png](after/09-removed.png)
![09-table-after-removal.png](after/09-table-after-removal.png)
