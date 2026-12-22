# Object explorer date facet: when every matching object has the same date, the chart shows a second, backwards bucket

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/123

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Find a local product with a date property and rows
2. Open Retail 360 and its Employee objects
3. Open the Hire Date facet: the usual histogram
4. Filter Hire Date to one day (2019-06-10)
5. The facet of the filtered list
6. FAILED: backwards bucket shown: 2019-06-11 to 2019-06-10: 0 objects. Add as filter.

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-explorer-date-facet-single-day-bucket-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-explorer-date-facet-single-day-bucket-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-explorer-open.png](before/02-explorer-open.png)
![03-facet-unfiltered.png](before/03-facet-unfiltered.png)
![05-facet-one-day.png](before/05-facet-one-day.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Find a local product with a date property and rows
2. Open Retail 360 and its Employee objects
3. Open the Hire Date facet: the usual histogram
4. Filter Hire Date to one day (2019-06-10)
5. The facet of the filtered list
6. Switch to Staffing Demand and open the number property Hour of Day

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-explorer-date-facet-single-day-bucket-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-explorer-date-facet-single-day-bucket-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-explorer-open.png](after/02-explorer-open.png)
![03-facet-unfiltered.png](after/03-facet-unfiltered.png)
![05-facet-one-day.png](after/05-facet-one-day.png)
![06-facet-number.png](after/06-facet-number.png)
![failure.png](after/failure.png)
