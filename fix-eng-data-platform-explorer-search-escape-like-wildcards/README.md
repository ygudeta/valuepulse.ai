# Object explorer: searching for % or _ matches the wrong objects (LIKE wildcards are not escaped)

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/124

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open the Superhero product
2. Open the ontology graph and select the Superhero object type
3. Open the Data tab and Explore
4. Search for an underscore
5. Search for a percent sign
6. Search with an apostrophe
7. Search a plain word
8. Clear the search
9. Filter name starts with A
10. Filter name starts with underscore
11. Filter name contains percent

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-explorer-search-escape-like-wildcards-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-explorer-search-escape-like-wildcards-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-product.png](before/01-product.png)
![02-superhero-selected.png](before/02-superhero-selected.png)
![03-data-tab.png](before/03-data-tab.png)
![03-explore-open.png](before/03-explore-open.png)
![04-search-search-for-an-underscore.png](before/04-search-search-for-an-underscore.png)
![05-search-search-for-a-percent-sign.png](before/05-search-search-for-a-percent-sign.png)
![06-search-search-with-an-apostrophe.png](before/06-search-search-with-an-apostrophe.png)
![07-search-search-a-plain-word.png](before/07-search-search-a-plain-word.png)
![08-search-clear-the-search.png](before/08-search-clear-the-search.png)
![09-filter-filter-name-starts-with-a.png](before/09-filter-filter-name-starts-with-a.png)
![10-filter-filter-name-starts-with-underscore.png](before/10-filter-filter-name-starts-with-underscore.png)
![11-filter-filter-name-contains-percent.png](before/11-filter-filter-name-contains-percent.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the Superhero product
2. Open the ontology graph and select the Superhero object type
3. Open the Data tab and Explore
4. Search for an underscore
5. Search for a percent sign
6. Search with an apostrophe
7. Search a plain word
8. Clear the search
9. Filter name starts with A
10. Filter name starts with underscore
11. Filter name contains percent

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-explorer-search-escape-like-wildcards-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-explorer-search-escape-like-wildcards-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-product.png](after/01-product.png)
![02-driver-selected.png](after/02-driver-selected.png)
![02-superhero-selected.png](after/02-superhero-selected.png)
![03-data-tab.png](after/03-data-tab.png)
![03-explore-open.png](after/03-explore-open.png)
![04-search-search-for-an-underscore.png](after/04-search-search-for-an-underscore.png)
![05-search-search-for-50-percent.png](after/05-search-search-for-50-percent.png)
![05-search-search-for-a-percent-sign.png](after/05-search-search-for-a-percent-sign.png)
![06-search-search-with-an-apostrophe.png](after/06-search-search-with-an-apostrophe.png)
![07-search-search-a-plain-word.png](after/07-search-search-a-plain-word.png)
![08-search-clear-the-search.png](after/08-search-clear-the-search.png)
![09-filter-filter-name-starts-with-a.png](after/09-filter-filter-name-starts-with-a.png)
![10-filter-filter-name-starts-with-underscore.png](after/10-filter-filter-name-starts-with-underscore.png)
![11-filter-filter-name-contains-percent.png](after/11-filter-filter-name-contains-percent.png)
![failure.png](after/failure.png)
