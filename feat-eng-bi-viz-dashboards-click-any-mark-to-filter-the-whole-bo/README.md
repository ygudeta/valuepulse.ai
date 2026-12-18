# Dashboards: click any mark to filter the whole board

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/72

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Explorer: points and races of the 2016 season, straight from SQL
2. Open the board: every widget unfiltered
3. Click the 2016 point of Championship Points by Season
4. Cmd-click 2015 to add it to the selection
5. Remove the chip
6. Click the 2016 row of the Races Held Per Season table
7. Clear all
8. Keyboard: focus a mark, Enter selects, Escape clears
9. Keyboard on a table row: Enter selects 2016, Cmd+Enter adds 2015, Escape clears
10. Pick a constructor (no board filter for it): the widget says 'Not filtered by'
11. Gas Station board: pie slice (Customer Segment) filters the board
12. Reload the page: the selection is not saved, the board is unfiltered again
13. Map: pick a country region, it filters the board and shows in the same chip bar
14. Existing filter bar still works: open the Customer Segment list
15. Set up a board saved before this change (a page action, a link action) with three pages
16. Old board: the pie set to a page action jumps to its page; the bar set to a link opens it
17. Widget settings: 'When a mark is clicked' offers Filter board, Go to page, Open link, Off
18. Off: a click on that chart does nothing
19. Two pages: pick a season on page 1, page 2 is filtered too, and the selection is kept on return
20. PDF export with the season selection on: the deck is built with the filter and says so
21. Clear all, then export again: the export is unchanged by any selection

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-bi-viz-dashboards-click-any-mark-to-filter-the-whole-bo-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-bi-viz-dashboards-click-any-mark-to-filter-the-whole-bo-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-explorer-sql.png](after/01-explorer-sql.png)
![02-board-unfiltered.png](after/02-board-unfiltered.png)
![03-point-clicked-board-filtered.png](after/03-point-clicked-board-filtered.png)
![04-two-seasons.png](after/04-two-seasons.png)
![05-chip-removed.png](after/05-chip-removed.png)
![06-table-row-clicked.png](after/06-table-row-clicked.png)
![07-clear-all.png](after/07-clear-all.png)
![08-keyboard-cleared.png](after/08-keyboard-cleared.png)
![08-keyboard-selected.png](after/08-keyboard-selected.png)
![08-mark-focused.png](after/08-mark-focused.png)
![09-row-keyboard-added.png](after/09-row-keyboard-added.png)
![09-row-keyboard-cleared.png](after/09-row-keyboard-cleared.png)
![09-row-keyboard-selected.png](after/09-row-keyboard-selected.png)
![09-unmapped-note.png](after/09-unmapped-note.png)
![10-unmapped-note.png](after/10-unmapped-note.png)
![11-gas-unfiltered.png](after/11-gas-unfiltered.png)
![11-pie-slice-clicked.png](after/11-pie-slice-clicked.png)
![12-reload-unfiltered.png](after/12-reload-unfiltered.png)
![13-map-before-pick.png](after/13-map-before-pick.png)
![13-map-cleared.png](after/13-map-cleared.png)
![13-map-region-picked-chip-bar.png](after/13-map-region-picked-chip-bar.png)
![14-filter-bar-list-open.png](after/14-filter-bar-list-open.png)
![15-legacy-board-opened.png](after/15-legacy-board-opened.png)
![16-legacy-link-action-opened.png](after/16-legacy-link-action-opened.png)
![16-legacy-page-action-went-to-page.png](after/16-legacy-page-action-went-to-page.png)
![17-widget-setting-four-choices.png](after/17-widget-setting-four-choices.png)
![17-widget-setting-off.png](after/17-widget-setting-off.png)
![18-off-click-does-nothing.png](after/18-off-click-does-nothing.png)
![19-page1-selection-kept.png](after/19-page1-selection-kept.png)
![19-page1-selection.png](after/19-page1-selection.png)
![19-page2-filtered-chip-kept.png](after/19-page2-filtered-chip-kept.png)
![19-page2-unfiltered.png](after/19-page2-unfiltered.png)
![20-export-menu.png](after/20-export-menu.png)
![20-pdf-downloaded-with-selection.png](after/20-pdf-downloaded-with-selection.png)
![21-export-menu.png](after/21-export-menu.png)
![21-pdf-downloaded-no-selection.png](after/21-pdf-downloaded-no-selection.png)
![failure.png](after/failure.png)
