semantic_models:
  - table_name: badges
    name: "Community Member Badge Awards"
    type: Physical Table
    measures:
      - id: badge_count
        expr: "COUNT(Id)"
        synonyms: [badges awarded, badge awards, total badges, recognition events]
        desc: "Total number of badge award records."
      - id: distinct_badge_recipients
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique recipients, users awarded badges, distinct earners, badge earners]
        desc: "Number of unique users who received at least one badge."
      - id: distinct_badge_names
        expr: "COUNT(DISTINCT Name)"
        synonyms: [unique badges, badge types, distinct badge count, number of programs]
        desc: "Number of unique badge names present in the awards."
      - id: badges_per_recipient
        expr: "CAST(COUNT(Id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [average badges per user, badge depth, badges per member, awards per earner]
        desc: "Average number of badge awards per distinct recipient, calculated as badge count divided by distinct recipients."
      - id: distinct_award_timestamps
        expr: "COUNT(DISTINCT Date)"
        synonyms: [unique award times, distinct award events, distinct award moments]
        desc: "Number of unique recorded award date-time values."
    dimensions:
      - id: award_datetime
        type: derived
        logic: "DATETIME(Date)"
        synonyms: [award timestamp, badge date time, awarded at, event datetime]
        role: TimeIndex
      - id: award_date
        type: derived
        logic: "DATE(DATETIME(Date))"
        synonyms: [badge date, award day, date awarded]
        role: TimeIndex
      - id: award_year
        type: derived
        logic: "YEAR(DATE(DATETIME(Date)))"
        synonyms: [year awarded, badge year, award calendar year]
        role: MeasureCandidate
      - id: award_month
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(DATETIME(Date))), MONTH(DATE(DATETIME(Date))), 1)"
        synonyms: [award month, monthly period, badge month, month of issue]
        role: TimeIndex
      - id: award_day_of_week
        type: derived
        logic: "STRFTIME('%A', CAST(DATETIME(Date) AS TIMESTAMP))"
        synonyms: [weekday, day of week, weekday awarded]
        role: SliceKey
      - id: award_hour_of_day
        type: derived
        logic: "EXTRACT(HOUR FROM DATETIME(Date))"
        synonyms: [hour awarded, hour of day, award hour]
        role: MeasureCandidate
      - id: time_of_day_band
        type: derived
        logic: "CASE WHEN EXTRACT(HOUR FROM DATETIME(Date)) BETWEEN 0 AND 5 THEN 'Overnight' WHEN EXTRACT(HOUR FROM DATETIME(Date)) BETWEEN 6 AND 11 THEN 'Morning' WHEN EXTRACT(HOUR FROM DATETIME(Date)) BETWEEN 12 AND 17 THEN 'Afternoon' ELSE 'Evening' END"
        synonyms: [daypart, time band, part of day, time segment]
        role: SliceKey
      - id: badge_name
        type: derived
        logic: "Name"
        synonyms: [badge, achievement name, recognition name, program name]
        role: SliceKey
      - id: recipient_user_id
        type: derived
        logic: "UserId"
        synonyms: [user id, member id, account id, recipient id]
        role: MeasureCandidate
      - id: first_badge_flag
        type: derived
        logic: "CASE WHEN ROW_NUMBER() OVER (PARTITION BY UserId ORDER BY DATETIME(Date), Id) = 1 THEN 'First Badge' ELSE 'Subsequent Badge' END"
        synonyms: [first award indicator, initial badge, badge sequence, milestone flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Date (nvarchar): The calendar date associated with the record, stored as text rather than a native date type.
        observed: 79,851 rows, 0% empty, 65,586 distinct, range 2010-07-19 19:39:07.0 .. 2014-09-14 02:31:28.0, format YYYY-MM-DD hh:mm:ss
      - Id (bigint): The unique system-generated identifier for the record.
        observed: 79,851 rows, 0% empty, 79,851 distinct, range 1 .. 92240
      - Name (nvarchar): The textual name of the person or entity associated with the record.
        observed: 79,851 rows, 0% empty, 153 distinct
      - UserId (bigint): The unique identifier of the user associated with the record.
        observed: 79,851 rows, 0% empty, 25,078 distinct
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON badges.UserId = users.Id"
        cardinality: many_to_one
  - table_name: comments
    name: "Community Post Comments Engagement Data"
    type: Physical Table
    measures:
      - id: Score
        expr: "SUM(Score)"
        synonyms: [rating, votes, net votes]
        desc: "The net numeric rating of the record based on community votes."
      - id: comment_count
        expr: "COUNT(Id)"
        synonyms: [number of comments, comment volume, total comments]
        desc: "Total number of comment records in the table."
      - id: distinct_commenters
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique commenters, active commenters, unique users commenting, participant count]
        desc: "Number of unique users who posted at least one comment, excluding records with no UserId."
      - id: posts_with_comments
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [discussed posts, commented posts, distinct posts engaged]
        desc: "Number of distinct posts that received at least one comment."
      - id: comments_per_post
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [average comments per post, post engagement depth, comment density]
        desc: "Average number of comments per post that has at least one comment."
      - id: comments_per_commenter
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [average comments per user, commenter activity rate, comments per active user]
        desc: "Average number of comments per distinct attributed commenter."
      - id: total_score
        expr: "SUM(Score)"
        synonyms: [total votes, sum of comment scores, net comment rating]
        desc: "Sum of net community vote scores across all comments."
      - id: average_score
        expr: "AVG(CAST(Score AS REAL))"
        synonyms: [mean score, average rating, avg comment votes]
        desc: "Mean net vote score per comment."
      - id: max_score
        expr: "MAX(Score)"
        synonyms: [top comment score, peak score, highest rated comment]
        desc: "Highest net vote score received by any single comment."
      - id: zero_score_comment_count
        expr: "SUM(CASE WHEN Score = 0 THEN 1 ELSE 0 END)"
        synonyms: [unvoted comments, neutral comments, zero score count]
        desc: "Number of comments with a net score of exactly zero."
      - id: unattributed_comment_count
        expr: "SUM(CASE WHEN UserId IS NULL THEN 1 ELSE 0 END)"
        synonyms: [comments without user, anonymous comments, missing user comments]
        desc: "Number of comments where the UserId is missing."
      - id: display_name_populated_count
        expr: "COUNT(UserDisplayName)"
        synonyms: [named commenters, comments with visible name, display name count]
        desc: "Number of comments where a public display name is recorded."
      - id: average_comment_length
        expr: "AVG(CAST(LENGTH(CAST(\"Text\" AS TEXT)) AS REAL))"
        synonyms: [avg text length, mean comment size, average characters per comment]
        desc: "Mean character length of the comment text."
    dimensions:
      - id: creation_year
        type: derived
        logic: "YEAR(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%d %H:%M:%S')))"
        synonyms: [comment year, year posted, annual activity]
        role: MeasureCandidate
      - id: creation_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_TIME(CreationDate, '%Y-%m-%d %H:%M:%S'))"
        synonyms: [comment month, monthly activity period, year month]
        role: SliceKey
      - id: creation_hour_of_day
        type: derived
        logic: "EXTRACT(hour FROM STR_TO_TIME(CreationDate, '%Y-%m-%d %H:%M:%S'))"
        synonyms: [posting hour, time of day, hourly activity]
        role: MeasureCandidate
      - id: creation_weekday_number
        type: derived
        logic: "EXTRACT(DAYOFWEEK FROM STR_TO_TIME(CreationDate, '%Y-%m-%d %H:%M:%S'))"
        synonyms: [day of week, weekday activity, posting weekday]
        role: MeasureCandidate
      - id: score_band
        type: derived
        logic: "CASE WHEN Score = 0 THEN '0' WHEN Score BETWEEN 1 AND 4 THEN '1-4' WHEN Score BETWEEN 5 AND 9 THEN '5-9' WHEN Score BETWEEN 10 AND 19 THEN '10-19' ELSE '20+' END"
        synonyms: [score group, rating band, vote range]
        role: SliceKey
      - id: user_attribution_status
        type: derived
        logic: "CASE WHEN UserId IS NULL THEN 'Unattributed' ELSE 'Attributed' END"
        synonyms: [user linked status, anonymous vs known commenter, attribution flag]
        role: SliceKey
      - id: display_name_status
        type: derived
        logic: "CASE WHEN UserDisplayName IS NULL OR UserDisplayName = '' THEN 'No Display Name' ELSE 'Has Display Name' END"
        synonyms: [name shown flag, public name status, display name flag]
        role: SliceKey
      - id: post_id
        type: derived
        logic: "PostId"
        synonyms: [discussion id, parent post, thread id]
        role: MeasureCandidate
      - id: commenter_user_id
        type: derived
        logic: "UserId"
        synonyms: [user id, author id, contributor id]
        role: MeasureCandidate
      - id: commenter_display_name
        type: derived
        logic: "UserDisplayName"
        synonyms: [username, screen name, public name]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - CreationDate (nvarchar): The date and time when the record was originally created, stored as text.
        observed: 174,285 rows, 0% empty, 174,100 distinct, range 2009-02-02 14:45:19.0 .. 2014-09-14 02:04:27.0, format YYYY-MM-DD hh:mm:ss
      - Id (bigint): The unique system-generated primary key for the record.
        observed: 174,285 rows, 0% empty, 174,285 distinct, range 1 .. 221292
      - PostId (bigint): The unique identifier of the post to which the record belongs or relates.
        observed: 174,285 rows, 0% empty, 53,416 distinct, range 1 .. 115376
      - Score (bigint): The net numeric rating of the record based on community votes.
        observed: 174,285 rows, 0% empty, 36 distinct, range 0 .. 90
      - Text (nvarchar): The free-form body content submitted by the user, such as a post or comment.
        observed: 174,285 rows, 0% empty, 173,566 distinct, range -----  Data ----- .. ΓÖª: Thank you!
      - UserDisplayName (nvarchar): The public name a user has chosen to show alongside their activity.
        observed: 174,285 rows, 98.4% empty, 924 distinct
      - UserId (bigint): The unique system identifier of the user who created the record.
        observed: 174,285 rows, 1.6% empty, 13,647 distinct
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON comments.UserId = users.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON comments.PostId = posts.Id"
        cardinality: many_to_one
  - table_name: postHistory
    name: "Community Post Change History"
    type: Physical Table
    measures:
      - id: total_revision_events
        expr: "COUNT(Id)"
        synonyms: [history events, post history count, total history records, revision count]
        desc: "Count of all post history records (every edit, title or tag change, and status event)."
      - id: distinct_revisions
        expr: "COUNT(DISTINCT RevisionGUID)"
        synonyms: [unique revisions, revision groups, revision GUID count]
        desc: "Count of unique revision GUIDs, where each GUID groups the history records belonging to one revision."
      - id: posts_revised
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [revised posts, posts with history, distinct posts edited]
        desc: "Count of distinct posts that have at least one history event."
      - id: active_editors
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [distinct editors, unique users, contributors, active users]
        desc: "Count of distinct user IDs that performed at least one post history action, excluding null user IDs."
      - id: avg_events_per_post
        expr: "CAST(COUNT(Id) AS REAL) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [events per post, revision intensity, edit density]
        desc: "Average number of history events per revised post, calculated as total events divided by distinct posts."
      - id: initial_post_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (1, 2, 3) THEN 1 ELSE 0 END)"
        synonyms: [initial post records, original content events, creation events]
        desc: "Count of events recording the initial title, body, or tags of a question (type IDs 1, 2, 3)."
      - id: content_edit_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (4, 5, 6) THEN 1 ELSE 0 END)"
        synonyms: [edit count, content revisions, post edits]
        desc: "Count of title, body, and tag edit events (type IDs 4, 5, 6)."
      - id: title_edit_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 4 THEN 1 ELSE 0 END)"
        synonyms: [title edits, title revisions]
        desc: "Count of events where the post title was edited (type ID 4)."
      - id: body_edit_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 5 THEN 1 ELSE 0 END)"
        synonyms: [body edits, body revisions, content edits]
        desc: "Count of events where the post body was edited (type ID 5)."
      - id: tag_edit_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 6 THEN 1 ELSE 0 END)"
        synonyms: [tag edits, tag revisions, tag changes]
        desc: "Count of events where tags were edited (type ID 6)."
      - id: suggested_edits_applied
        expr: "SUM(CASE WHEN PostHistoryTypeId = 24 THEN 1 ELSE 0 END)"
        synonyms: [applied suggestions, accepted edits, suggested edit count]
        desc: "Count of events where a suggested edit was applied (type ID 24)."
      - id: rollback_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (7, 8, 9) THEN 1 ELSE 0 END)"
        synonyms: [reverts, rollbacks, restored versions]
        desc: "Count of events where the body, title, or tags were rolled back to an earlier version (type IDs 7, 8, 9)."
      - id: moderation_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (10, 11, 12, 13, 14, 15, 16, 19, 33, 34) THEN 1 ELSE 0 END)"
        synonyms: [moderation workload, moderator actions, status events, admin actions]
        desc: "Count of moderation and status events: closed, reopened, deleted, undeleted, locked, unlocked, community owned, merged, notice added, and notice removed (type IDs 10, 11, 12, 13, 14, 15, 16, 19, 33, 3..."
      - id: closure_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 10 THEN 1 ELSE 0 END)"
        synonyms: [post closures, closed posts, close actions]
        desc: "Count of events where a post was closed (type ID 10)."
      - id: deletion_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 12 THEN 1 ELSE 0 END)"
        synonyms: [post deletions, deleted posts, delete actions]
        desc: "Count of events where a post was deleted (type ID 12)."
      - id: lock_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 14 THEN 1 ELSE 0 END)"
        synonyms: [post locks, locked posts]
        desc: "Count of events where a post was locked (type ID 14)."
      - id: anonymous_event_count
        expr: "SUM(CASE WHEN UserId IS NULL THEN 1 ELSE 0 END)"
        synonyms: [unattributed events, events with no user, null user events]
        desc: "Count of history events with no UserId recorded."
      - id: commented_event_count
        expr: "SUM(CASE WHEN NOT NULLIF(LTRIM(RTRIM(Comment)), '') IS NULL THEN 1 ELSE 0 END)"
        synonyms: [explained edits, commented revisions, edits with reason]
        desc: "Count of history events where the editor entered a non-blank comment explaining the change."
      - id: comment_rate
        expr: "CAST(SUM(CASE WHEN NOT NULLIF(LTRIM(RTRIM(Comment)), '') IS NULL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(Id), 0)"
        synonyms: [comment percentage, explanation rate, documented edit share]
        desc: "Share of history events that include a non-blank comment."
    dimensions:
      - id: PostHistoryTypeId
        type: physical
        column: "PostHistoryTypeId"
        column_in_sql: "PostHistoryTypeId"
        synonyms: [history type code, change type, event type ID]
        role: MeasureCandidate
      - id: event_type_name
        type: derived
        logic: "CASE PostHistoryTypeId WHEN 1 THEN 'Initial Title' WHEN 2 THEN 'Initial Body' WHEN 3 THEN 'Initial Tags' WHEN 4 THEN 'Title Edited' WHEN 5 THEN 'Body Edited' WHEN 6 THEN 'Tags Edited' WHEN 7 THEN 'Title Rolled Back' WHEN 8 THEN 'Body Rolled Back' WHEN 9 THEN 'Tags Rolled Back' WHEN 10 THEN 'Post Closed' WHEN 11 THEN 'Post Reopened' WHEN 12 THEN 'Post Deleted' WHEN 13 THEN 'Post Undeleted' WHEN 14 THEN 'Post Locked' WHEN 15 THEN 'Post Unlocked' WHEN 16 THEN 'Post Marked Community Owned' WHEN 19 THEN 'Question Merged' WHEN 24 THEN 'Suggested Edit Applied' WHEN 33 THEN 'Post Notice Added' WHEN 34 THEN 'Post Notice Removed' ELSE 'Unmapped Type' END"
        synonyms: [history type, change type, revision type, event name]
        role: SliceKey
      - id: event_category
        type: derived
        logic: "CASE WHEN PostHistoryTypeId IN (1, 2, 3) THEN 'Initial Post' WHEN PostHistoryTypeId IN (4, 5, 6, 24) THEN 'Content Edit' WHEN PostHistoryTypeId IN (7, 8, 9) THEN 'Rollback' WHEN PostHistoryTypeId IN (10, 11, 12, 13, 14, 15, 16, 19, 33, 34) THEN 'Moderation' ELSE 'Other' END"
        synonyms: [event group, action category, change category, activity type]
        role: SliceKey
      - id: is_content_change
        type: derived
        logic: "CASE WHEN PostHistoryTypeId IN (4, 5, 6, 7, 8, 9, 24) THEN 'Content Change' ELSE 'Non-Content Event' END"
        synonyms: [content edit flag, edit vs status, content event indicator]
        role: SliceKey
      - id: event_year
        type: derived
        logic: "YEAR(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%d %H:%M:%S')))"
        synonyms: [year, revision year, history year]
        role: MeasureCandidate
      - id: event_year_month
        type: derived
        logic: "CAST(STRFTIME('%Y-%m-%dT%H:%M:%S.%f', STR_TO_TIME(CreationDate, '%Y-%m-%d %H:%M:%S')) AS TEXT(7))"
        synonyms: [month, year month, monthly period, reporting month]
        role: SliceKey
      - id: event_hour_of_day
        type: derived
        logic: "EXTRACT(HOUR FROM STR_TO_TIME(CreationDate, '%Y-%m-%d %H:%M:%S'))"
        synonyms: [hour, time of day, edit hour]
        role: MeasureCandidate
      - id: post_id_band
        type: derived
        logic: "CASE WHEN PostId < 20000 THEN '0 - 19,999' WHEN PostId < 40000 THEN '20,000 - 39,999' WHEN PostId < 60000 THEN '40,000 - 59,999' WHEN PostId < 80000 THEN '60,000 - 79,999' WHEN PostId < 100000 THEN '80,000 - 99,999' ELSE '100,000 - 119,999' END"
        synonyms: [post range, post ID group, post cohort]
        role: SliceKey
      - id: has_comment
        type: derived
        logic: "CASE WHEN NULLIF(LTRIM(RTRIM(Comment)), '') IS NULL THEN 'No Comment' ELSE 'Has Comment' END"
        synonyms: [comment flag, explained change, has reason]
        role: SliceKey
      - id: has_body_text
        type: derived
        logic: "CASE WHEN NULLIF(LTRIM(RTRIM(Text)), '') IS NULL THEN 'No Text' ELSE 'Has Text' END"
        synonyms: [has content, text captured, content snapshot flag]
        role: SliceKey
      - id: user_attribution
        type: derived
        logic: "CASE WHEN UserId IS NULL THEN 'Unattributed' ELSE 'Attributed' END"
        synonyms: [user linkage, attributed vs unattributed, user known flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Comment (nvarchar): Free-text note the user entered to explain the reason for the post history change.
        observed: 303,155 rows, 59.8% empty, 42,792 distinct, range   .. Zoomed in on images
      - CreationDate (nvarchar): The date and time when the post history event occurred, stored as text rather than a native date type.
        observed: 303,155 rows, 0% empty, 189,959 distinct, range 2009-02-02 14:21:12.0 .. 2014-09-14 02:54:13.0, format YYYY-MM-DD hh:mm:ss
      - Id (bigint): The unique primary key identifying each post history record.
        observed: 303,155 rows, 0% empty, 303,155 distinct, range 1 .. 386848
      - PostHistoryTypeId (bigint): A code indicating the type of change recorded, such as title edit, body edit, or tag change.
        observed: 303,155 rows, 0% empty, 25 distinct, range 1 .. 38
        values: '2' (91,974) = Initial body text of a question; '5' (69,413) = Body edited; '3' (42,921) = Initial tags of a question; '1' (42,909) = Initial title of a question; '4' (16,008) = Title edited; '6' (12,731) = Tags edited; '25' (10,320); '24' (7,017) = Suggested edit applied; '16' (2,193) = Post marked community owned; '10' (1,798) = Post closed; '36' (1,476); '33' (1,215) = Post notice added; '34' (1,043) = Post notice removed; '13' (470) = Post undeleted; '12' (467) = Post deleted; '38' (274); '14' (219) = Post locked; '11' (189) = Post reopened; '8' (174) = Body rolled back to earlier version; '37' (84); '35' (79); '7' (49) = Title rolled back to earlier version; '15' (49) = Post unlocked; '19' (45) = Question merged with another post; '9' (38) = Tags rolled back to earlier version
      - PostId (bigint): The unique identifier of the post to which the history event applies.
        observed: 303,155 rows, 0% empty, 91,976 distinct, range 1 .. 115378
      - RevisionGUID (nvarchar): A globally unique identifier that groups the history records belonging to a single revision.
        observed: 303,155 rows, 0% empty, 193,951 distinct, range 00000000-0000-0000-0000-000000000000 .. ffffd732-af8d-4bbf-b781-27eac5afeedd
      - Text (nvarchar): The content of the post at the time of this history event, such as a post body, title, or tags.
        observed: 303,155 rows, 8.1% empty, 250,115 distinct, range                                                             ... .. ΓÇó	Since this is time series data you would be well advised...
      - UserDisplayName (nvarchar): The public name shown for the user who made the post history change.
        observed: 303,155 rows, 98.4% empty, 1,153 distinct
      - UserId (bigint): The unique identifier of the user who performed the post history action.
        observed: 303,155 rows, 7% empty, 22,107 distinct, range -1 .. 55746
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON postHistory.UserId = users.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON postHistory.PostId = posts.Id"
        cardinality: many_to_one
  - table_name: postLinks
    name: "Community Post Relationship Links"
    type: Physical Table
    measures:
      - id: total_post_links
        expr: "COUNT(Id)"
        synonyms: [total links, link count, post link volume]
        desc: "Count of all post link records, covering both related links and duplicate links."
      - id: related_link_count
        expr: "COUNT(CASE WHEN LinkTypeId = 1 THEN Id END)"
        synonyms: [related links, non-duplicate links, related post links]
        desc: "Count of links of type 1, which are related links between two posts that are not duplicates."
      - id: duplicate_link_count
        expr: "COUNT(CASE WHEN LinkTypeId = 3 THEN Id END)"
        synonyms: [duplicate links, duplicate markings, duplicate question links]
        desc: "Count of links of type 3, where one question is marked as a duplicate of another post."
      - id: duplicate_link_rate
        expr: "CAST(COUNT(CASE WHEN LinkTypeId = 3 THEN Id END) AS REAL(18, 4)) / NULLIF(COUNT(Id), 0)"
        synonyms: [duplicate percentage, duplicate share, duplicate question rate]
        desc: "Share of all post links that are duplicate links (LinkTypeId = 3)."
      - id: distinct_source_posts
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with links, linking posts, source post count]
        desc: "Number of distinct posts (PostId) that contain at least one link."
      - id: distinct_related_posts
        expr: "COUNT(DISTINCT RelatedPostId)"
        synonyms: [linked-to posts, target posts, referenced posts]
        desc: "Number of distinct posts (RelatedPostId) that are linked to by at least one source post."
      - id: distinct_duplicate_source_posts
        expr: "COUNT(DISTINCT CASE WHEN LinkTypeId = 3 THEN PostId END)"
        synonyms: [questions marked duplicate, duplicate questions, flagged duplicate posts]
        desc: "Number of distinct posts flagged as duplicates through a duplicate link (LinkTypeId = 3)."
      - id: distinct_duplicate_target_posts
        expr: "COUNT(DISTINCT CASE WHEN LinkTypeId = 3 THEN RelatedPostId END)"
        synonyms: [original posts, canonical posts, duplicate targets]
        desc: "Number of distinct posts referenced as the original in a duplicate link (LinkTypeId = 3)."
      - id: links_per_source_post
        expr: "CAST(COUNT(Id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [average links per post, link density, links per linking post]
        desc: "Average number of post links per distinct source post."
    dimensions:
      - id: LinkTypeId
        type: physical
        column: "LinkTypeId"
        column_in_sql: "LinkTypeId"
        synonyms: [link type code, relationship type, link category]
        role: MeasureCandidate
      - id: link_type
        type: derived
        logic: "CASE WHEN LinkTypeId = 1 THEN 'Related' WHEN LinkTypeId = 3 THEN 'Duplicate' ELSE 'Unknown' END"
        synonyms: [link category, relationship type, link kind]
        role: SliceKey
      - id: link_creation_date
        type: derived
        logic: "DATE(LEFT(CAST(CreationDate AS TEXT), 10))"
        synonyms: [link date, created date, link day]
        role: TimeIndex
      - id: link_creation_year
        type: derived
        logic: "CAST(LEFT(CAST(CreationDate AS TEXT), 4) AS INTEGER)"
        synonyms: [link year, creation year, year created]
        role: MeasureCandidate
      - id: link_creation_year_month
        type: derived
        logic: "SUBSTRING(CreationDate, 1, 7)"
        synonyms: [link month, monthly period, year month]
        role: SliceKey
      - id: link_creation_hour
        type: derived
        logic: "SUBSTRING(CreationDate, 12, 2)"
        synonyms: [hour of day, creation hour, time of day]
        role: SliceKey
      - id: link_creation_weekday
        type: derived
        logic: "STRFTIME('%A', CAST(DATETIME(CreationDate) AS TIMESTAMP))"
        synonyms: [day of week, weekday, creation day name]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - CreationDate (nvarchar): The date and time when the post link was created, stored as text rather than a native date type.
        observed: 11,102 rows, 0% empty, 9,450 distinct, range 2010-07-21 14:47:33.0 .. 2014-09-13 20:54:31.0, format YYYY-MM-DD hh:mm:ss
      - Id (bigint): The unique system-generated identifier for each post link record.
        observed: 11,102 rows, 0% empty, 11,102 distinct, range 108 .. 3356789
      - LinkTypeId (bigint): Code indicating the kind of relationship between two linked posts, such as a related link or a duplicate link.
        observed: 11,102 rows, 0% empty, 2 distinct, range 1 .. 3
        values: '1' (10,186) = Related link between two posts, not a duplicate; '3' (916) = Duplicate link marking one question as a duplicate
      - PostId (bigint): The unique identifier of the source post that contains the link.
        observed: 11,102 rows, 0% empty, 7,604 distinct, range 4 .. 115360
      - RelatedPostId (bigint): The unique identifier of the post that the source post is linked to.
        observed: 11,102 rows, 0% empty, 5,177 distinct, range 1 .. 115163
    joins:
      - target_table: posts
        condition: "LEFT JOIN posts ON postLinks.PostId = posts.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON postLinks.RelatedPostId = posts.Id"
        cardinality: many_to_one
  - table_name: posts
    name: "Community Forum Posts Activity"
    type: Physical Table
    measures:
      - id: FavoriteCount
        expr: "SUM(FavoriteCount)"
        synonyms: [bookmark count, favorites, saved count]
        desc: "The number of times users have marked the post as a favorite."
      - id: CommentCount
        expr: "SUM(CommentCount)"
        synonyms: [number of comments, comments, discussion count]
        desc: "The number of comments attached to the post."
      - id: AnswerCount
        expr: "SUM(AnswerCount)"
        synonyms: [number of answers, answers, response count]
        desc: "The number of answers submitted in response to the post."
      - id: ViewCount
        expr: "SUM(ViewCount)"
        synonyms: [views, page views, total views]
        desc: "The total number of times the post has been viewed."
      - id: Score
        expr: "SUM(Score)"
        synonyms: [net votes, vote score, rating]
        desc: "The net community vote score for the post, calculated as upvotes minus downvotes."
      - id: total_posts
        expr: "COUNT(Id)"
        synonyms: [post count, total content items, number of posts]
        desc: "Count of all post records across all post types."
      - id: question_count
        expr: "COUNT(CASE WHEN PostTypeId = 1 THEN Id END)"
        synonyms: [questions asked, number of questions, question volume]
        desc: "Count of posts with PostTypeId 1, which are questions posted by community members."
      - id: answer_count_posts
        expr: "COUNT(CASE WHEN PostTypeId = 2 THEN Id END)"
        synonyms: [answers submitted, number of answers, answer volume]
        desc: "Count of posts with PostTypeId 2, which are answers contributed to a question."
      - id: unanswered_question_count
        expr: "COUNT(CASE WHEN PostTypeId = 1 AND COALESCE(AnswerCount, 0) = 0 THEN Id END)"
        synonyms: [unanswered questions, questions without answers, open unanswered topics]
        desc: "Count of questions (PostTypeId 1) with zero answers or a null answer count."
      - id: unanswered_question_rate
        expr: "COUNT(CASE WHEN PostTypeId = 1 AND COALESCE(AnswerCount, 0) = 0 THEN Id END) * 1.0 / NULLIF(COUNT(CASE WHEN PostTypeId = 1 THEN Id END), 0)"
        synonyms: [unanswered percentage, no-answer rate, proportion of unanswered questions]
        desc: "Share of questions that have zero answers."
      - id: questions_with_accepted_answer
        expr: "COUNT(CASE WHEN PostTypeId = 1 AND NOT AcceptedAnswerId IS NULL THEN Id END)"
        synonyms: [resolved questions, accepted answer count, questions solved]
        desc: "Count of questions (PostTypeId 1) that have an accepted answer identifier."
      - id: accepted_answer_rate
        expr: "COUNT(CASE WHEN PostTypeId = 1 AND NOT AcceptedAnswerId IS NULL THEN Id END) * 1.0 / NULLIF(COUNT(CASE WHEN PostTypeId = 1 THEN Id END), 0)"
        synonyms: [answer acceptance rate, resolution rate, percent questions solved]
        desc: "Share of questions that have an accepted answer."
      - id: avg_answers_per_question
        expr: "AVG(CASE WHEN PostTypeId = 1 THEN AnswerCount END)"
        synonyms: [average answers, answers per question, mean answer count]
        desc: "Average AnswerCount across questions (PostTypeId 1), ignoring null values."
      - id: total_answer_count
        expr: "SUM(AnswerCount)"
        synonyms: [sum of answers, total answers recorded, answer total]
        desc: "Sum of the AnswerCount field across all posts."
      - id: total_views
        expr: "SUM(ViewCount)"
        synonyms: [views, total page views, post views]
        desc: "Sum of ViewCount across all posts."
      - id: avg_views_per_post
        expr: "AVG(ViewCount)"
        synonyms: [mean views, average views, views per post]
        desc: "Average ViewCount per post, ignoring null values."
      - id: total_score
        expr: "SUM(Score)"
        synonyms: [net votes, total votes, sum of scores]
        desc: "Sum of net community vote scores across all posts."
      - id: avg_score_per_post
        expr: "AVG(Score)"
        synonyms: [average votes, mean score, average rating]
        desc: "Average net community vote score per post."
      - id: total_favorites
        expr: "SUM(FavoriteCount)"
        synonyms: [favorite count, bookmarks, total favorites]
        desc: "Sum of FavoriteCount across all posts."
      - id: total_comments
        expr: "SUM(CommentCount)"
        synonyms: [comment volume, number of comments, comments total]
        desc: "Sum of CommentCount across all posts."
      - id: avg_comments_per_post
        expr: "AVG(CommentCount)"
        synonyms: [mean comments, comments per post, comment density]
        desc: "Average number of comments attached to each post."
      - id: distinct_contributors
        expr: "COUNT(DISTINCT OwnerUserId)"
        synonyms: [active authors, unique posters, number of contributors]
        desc: "Count of distinct owner user identifiers who created posts."
      - id: posts_per_contributor
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT OwnerUserId), 0)"
        synonyms: [posts per user, contribution intensity, average posts per author]
        desc: "Average number of posts per distinct owner user."
      - id: avg_hours_creation_to_last_activity
        expr: "AVG(CAST((JULIANDAY(DATETIME(LasActivityDate)) - JULIANDAY(DATETIME(CreaionDate))) * 1440.0 AS INTEGER) / 60.0)"
        synonyms: [average activity lifespan, hours to last activity, post engagement duration]
        desc: "Average elapsed hours between post creation and its most recent activity date."
      - id: closed_post_count
        expr: "COUNT(CASE WHEN NOT ClosedDate IS NULL THEN Id END)"
        synonyms: [closed questions, locked posts, closed content]
        desc: "Count of posts that have a closed date, meaning they were closed to new answers or edits."
      - id: community_owned_post_count
        expr: "COUNT(CASE WHEN NOT CommunityOwnedDate IS NULL THEN Id END)"
        synonyms: [community wiki posts, community owned content, wiki conversions]
        desc: "Count of posts converted to community ownership."
      - id: edited_post_count
        expr: "COUNT(CASE WHEN NOT LastEditDate IS NULL THEN Id END)"
        synonyms: [revised posts, posts with edits, edit count]
        desc: "Count of posts that have at least one recorded last edit date."
    dimensions:
      - id: PostTypeId
        type: physical
        column: "PostTypeId"
        column_in_sql: "PostTypeId"
        synonyms: [post type code, post category, content type]
        role: MeasureCandidate
      - id: post_type_label
        type: derived
        logic: "CASE PostTypeId WHEN 1 THEN 'Question' WHEN 2 THEN 'Answer' WHEN 3 THEN 'Orphaned Tag Wiki' WHEN 4 THEN 'Tag Wiki Excerpt' WHEN 5 THEN 'Tag Wiki' WHEN 6 THEN 'Moderator Nomination' WHEN 7 THEN 'Wiki Placeholder' ELSE 'Unknown' END"
        synonyms: [post category, content type, post kind]
        role: SliceKey
      - id: content_group
        type: derived
        logic: "CASE WHEN PostTypeId = 1 THEN 'Question' WHEN PostTypeId = 2 THEN 'Answer' ELSE 'Other' END"
        synonyms: [high level content type, question or answer, content bucket]
        role: SliceKey
      - id: creation_year
        type: derived
        logic: "YEAR(DATE(DATETIME(CreaionDate)))"
        synonyms: [year posted, post year, year of creation]
        role: MeasureCandidate
      - id: creation_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(DATETIME(CreaionDate))), '-Q', EXTRACT(QUARTER FROM DATETIME(CreaionDate)))"
        synonyms: [quarter posted, quarterly period, fiscal quarter]
        role: SliceKey
      - id: creation_month_start
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(DATETIME(CreaionDate))), MONTH(DATE(DATETIME(CreaionDate))), 1)"
        synonyms: [month posted, monthly period, month of creation]
        role: TimeIndex
      - id: creation_weekday
        type: derived
        logic: "STRFTIME('%A', CAST(DATETIME(CreaionDate) AS TIMESTAMP))"
        synonyms: [day of week, posting weekday, weekday posted]
        role: SliceKey
      - id: answer_status
        type: derived
        logic: "CASE WHEN PostTypeId = 1 THEN CASE WHEN COALESCE(AnswerCount, 0) > 0 THEN 'Answered' ELSE 'Unanswered' END ELSE 'Not a Question' END"
        synonyms: [answered status, response status, question resolution state]
        role: SliceKey
      - id: has_accepted_answer
        type: derived
        logic: "CASE WHEN AcceptedAnswerId IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [accepted answer flag, solved flag, has accepted solution]
        role: SliceKey
      - id: score_band
        type: derived
        logic: "CASE WHEN Score < 0 THEN 'Negative' WHEN Score = 0 THEN 'Zero' WHEN Score BETWEEN 1 AND 9 THEN '1 to 9' WHEN Score BETWEEN 10 AND 49 THEN '10 to 49' ELSE '50 or more' END"
        synonyms: [vote band, rating band, popularity tier]
        role: SliceKey
      - id: view_band
        type: derived
        logic: "CASE WHEN ViewCount IS NULL THEN 'Not Recorded' WHEN ViewCount < 100 THEN 'Under 100' WHEN ViewCount < 1000 THEN '100 to 999' WHEN ViewCount < 10000 THEN '1000 to 9999' ELSE '10000 or more' END"
        synonyms: [traffic band, view tier, reach band]
        role: SliceKey
      - id: answer_count_band
        type: derived
        logic: "CASE WHEN COALESCE(AnswerCount, 0) = 0 THEN '0' WHEN AnswerCount BETWEEN 1 AND 4 THEN '1 to 4' WHEN AnswerCount BETWEEN 5 AND 9 THEN '5 to 9' ELSE '10 or more' END"
        synonyms: [answer band, response volume band, number of answers group]
        role: SliceKey
      - id: favorite_band
        type: derived
        logic: "CASE WHEN COALESCE(FavoriteCount, 0) = 0 THEN 'None' WHEN FavoriteCount BETWEEN 1 AND 9 THEN '1 to 9' ELSE '10 or more' END"
        synonyms: [bookmark band, favorite tier, popularity by favorites]
        role: SliceKey
      - id: post_lifecycle_status
        type: derived
        logic: "CASE WHEN ClosedDate IS NULL THEN 'Open' ELSE 'Closed' END"
        synonyms: [open or closed, closure status, post status]
        role: SliceKey
      - id: ownership_type
        type: derived
        logic: "CASE WHEN CommunityOwnedDate IS NULL THEN 'Individually Owned' ELSE 'Community Owned' END"
        synonyms: [community wiki flag, owner type, community ownership]
        role: SliceKey
      - id: is_tagged
        type: derived
        logic: "CASE WHEN Tags IS NULL THEN 'Untagged' ELSE 'Tagged' END"
        synonyms: [has tags, tagged content, topic labeled]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - AcceptedAnswerId (bigint): The identifier of the answer that the question owner has marked as accepted.
        observed: 91,966 rows, 84% empty, 14,697 distinct, range 5 .. 115345
      - AnswerCount (bigint): The number of answers submitted in response to the post.
        observed: 91,966 rows, 53.3% empty, 31 distinct, range 0 .. 136
      - Body (nvarchar): The full text content of the post, including the question, answer, or other message.
        observed: 91,966 rows, 0.2% empty, 91,732 distinct, range 

<p>If I have understood correctly, then the problem is to ... .. Xorshift is a class of simple, extremely fast random number ...
      - ClosedDate (nvarchar): The date and time when the post was closed to new answers or edits.
        observed: 91,966 rows, 98.2% empty, 1,610 distinct, range 2010-07-19 20:19:46.0 .. 2014-09-13 19:29:33.0, format YYYY-MM-DD hh:mm:ss
      - CommentCount (bigint): The number of comments attached to the post.
        observed: 91,966 rows, 0% empty, 39 distinct, range 0 .. 45
      - CommunityOwnedDate (nvarchar): The date and time when the post was converted to community-owned, meaning no single user owns it.
        observed: 91,966 rows, 97.3% empty, 1,938 distinct, range 2010-07-19 19:13:28.0 .. 2014-09-11 14:06:19.0, format YYYY-MM-DD hh:mm:ss
      - CreaionDate (nvarchar): The date and time when the post was originally created.
        observed: 91,966 rows, 0% empty, 91,255 distinct, range 2009-02-02 14:21:12.0 .. 2014-09-14 02:09:23.0, format YYYY-MM-DD hh:mm:ss
      - FavoriteCount (bigint): The number of times users have marked the post as a favorite.
        observed: 91,966 rows, 85.6% empty, 77 distinct, range 0 .. 233
      - Id (bigint): The unique system identifier for each post record.
        observed: 91,966 rows, 0% empty, 91,966 distinct, range 1 .. 115378
      - LasActivityDate (nvarchar): The date and time of the most recent activity on the post, including edits, answers, comments, or votes.
        observed: 91,966 rows, 0% empty, 72,647 distinct, range 2009-02-02 14:24:31.0 .. 2014-09-14 02:54:13.0, format YYYY-MM-DD hh:mm:ss
      - LastEditDate (nvarchar): The date and time when the post was most recently edited.
        observed: 91,966 rows, 51% empty, 44,925 distinct, range 2010-07-19 19:21:15.0 .. 2014-09-14 02:54:13.0, format YYYY-MM-DD hh:mm:ss
      - LastEditorDisplayName (nvarchar): The display name of the user who most recently edited the post.
        observed: 91,966 rows, 99.5% empty, 59 distinct
      - LastEditorUserId (bigint): The unique identifier of the user who most recently edited the post.
        observed: 91,966 rows, 51.5% empty, 6,578 distinct, range -1 .. 55733
      - OwnerDisplayName (nvarchar): The display name of the user who created or owns the post.
        observed: 91,966 rows, 97.3% empty, 1,603 distinct
      - OwnerUserId (bigint): The unique identifier of the user who created or owns the post.
        observed: 91,966 rows, 1.5% empty, 21,979 distinct, range -1 .. 55746
      - ParentId (bigint): The identifier of the parent post that this post is linked to, such as the question for an answer.
        observed: 91,966 rows, 48.1% empty, 29,006 distinct, range 1 .. 115375
      - PostTypeId (bigint): The code indicating the type of post, such as question, answer, or wiki.
        observed: 91,966 rows, 0% empty, 7 distinct, range 1 .. 7
        values: '2' (47,755) = Answer contributed to a question; '1' (42,912) = Question posted by a community member; '5' (640) = Tag wiki, the full description for a tag; '4' (639) = Tag wiki excerpt, a short tag description; '6' (9) = Moderator nomination post; '3' (6) = Orphaned tag wiki no longer attached to a tag; '7' (5) = Wiki placeholder for a not-yet-written wiki
      - Score (bigint): The net community vote score for the post, calculated as upvotes minus downvotes.
        observed: 91,966 rows, 0% empty, 130 distinct, range -19 .. 192
      - Tags (nvarchar): The set of topic labels associated with the post, typically stored as a delimited string.
        observed: 91,966 rows, 53.3% empty, 28,528 distinct, range <absolute-risk> .. <z-test>
      - Title (nvarchar): The headline or subject text summarizing the post's content.
        observed: 91,966 rows, 53.3% empty, 42,869 distinct, range   How to perform pooled cross-sectional time series analysis... .. ΓÇ£The statistician should set the probability of Type I err...
      - ViewCount (bigint): The total number of times the post has been viewed.
        observed: 91,966 rows, 53.3% empty, 3,714 distinct, range 1 .. 175495
    joins:
      - target_table: votes
        condition: "LEFT JOIN votes ON posts.Id = votes.PostId"
        cardinality: many_to_one
      - target_table: comments
        condition: "LEFT JOIN comments ON posts.Id = comments.PostId"
        cardinality: many_to_one
      - target_table: postHistory
        condition: "LEFT JOIN postHistory ON posts.Id = postHistory.PostId"
        cardinality: many_to_one
      - target_table: users
        condition: "LEFT JOIN users ON posts.OwnerUserId = users.Id"
        cardinality: many_to_one
      - target_table: users
        condition: "LEFT JOIN users ON posts.LastEditorUserId = users.Id"
        cardinality: many_to_one
      - target_table: postLinks
        condition: "LEFT JOIN postLinks ON posts.Id = postLinks.PostId"
        cardinality: many_to_one
      - target_table: postLinks
        condition: "LEFT JOIN postLinks ON posts.Id = postLinks.RelatedPostId"
        cardinality: many_to_one
      - target_table: tags
        condition: "LEFT JOIN tags ON posts.Id = tags.WikiPostId"
        cardinality: many_to_one
      - target_table: tags
        condition: "LEFT JOIN tags ON posts.Id = tags.ExcerptPostId"
        cardinality: many_to_one
  - table_name: tags
    name: "Community Discussion Topic Tags"
    type: Physical Table
    measures:
      - id: Count
        expr: "SUM(Count)"
        synonyms: [usage count, tag count, frequency]
        desc: "The number of times a tag has been used across posts."
      - id: total_tag_usage
        expr: "SUM(\"Count\")"
        synonyms: [total tag uses, total tag applications, tag usage total, overall topic usage]
        desc: "Sum of the Count column, representing the total number of times tags have been applied across posts."
      - id: average_tag_usage
        expr: "AVG(CAST(\"Count\" AS REAL))"
        synonyms: [average tag count, mean tag usage, avg uses per tag]
        desc: "Average number of times a tag has been used across posts."
      - id: max_tag_usage
        expr: "MAX(\"Count\")"
        synonyms: [peak tag usage, most used tag count, highest tag count]
        desc: "Highest usage count observed for any single tag."
      - id: tag_count
        expr: "COUNT(*)"
        synonyms: [number of tags, total tags, tag records, distinct topics]
        desc: "Number of tag records in the table."
      - id: tags_used_once
        expr: "SUM(CASE WHEN \"Count\" = 1 THEN 1 ELSE 0 END)"
        synonyms: [single-use tags, niche tags, one-time tags]
        desc: "Number of tags whose usage Count equals 1, indicating single-use or niche topics."
      - id: tags_with_wiki_post
        expr: "COUNT(WikiPostId)"
        synonyms: [wiki-linked tags, tags with wiki entries, tags with a wiki]
        desc: "Number of tag records linked to a wiki post (WikiPostId is not null)."
      - id: tags_with_excerpt_post
        expr: "COUNT(ExcerptPostId)"
        synonyms: [excerpt-linked tags, tags with summaries, tags with an excerpt]
        desc: "Number of tag records linked to an excerpt post (ExcerptPostId is not null)."
      - id: distinct_wiki_posts
        expr: "COUNT(DISTINCT WikiPostId)"
        synonyms: [unique wiki posts, wiki posts linked, wiki entry count]
        desc: "Number of unique wiki posts referenced by tags."
      - id: distinct_excerpt_posts
        expr: "COUNT(DISTINCT ExcerptPostId)"
        synonyms: [unique excerpt posts, excerpt posts linked, summary post count]
        desc: "Number of unique excerpt posts referenced by tags."
    dimensions:
      - id: TagName
        type: physical
        column: "TagName"
        column_in_sql: "TagName"
        synonyms: [tag label, tag text, category name]
        role: SliceKey
      - id: tag_name
        type: derived
        logic: "TagName"
        synonyms: [topic, tag, topic label, category label, subject]
        role: SliceKey
      - id: tag_first_letter
        type: derived
        logic: "UPPER(LEFT(CAST(TagName AS TEXT), 1))"
        synonyms: [tag initial, alphabetical group, topic letter]
        role: SliceKey
      - id: usage_band
        type: derived
        logic: "CASE WHEN \"Count\" = 1 THEN '1' WHEN \"Count\" BETWEEN 2 AND 9 THEN '2-9' WHEN \"Count\" BETWEEN 10 AND 99 THEN '10-99' WHEN \"Count\" BETWEEN 100 AND 999 THEN '100-999' ELSE '1000+' END"
        synonyms: [popularity band, usage tier, tag popularity group, usage category]
        role: SliceKey
      - id: has_wiki_post
        type: derived
        logic: "CASE WHEN WikiPostId IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [has wiki, wiki linked flag, wiki entry available]
        role: SliceKey
      - id: has_excerpt_post
        type: derived
        logic: "CASE WHEN ExcerptPostId IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [has excerpt, excerpt linked flag, summary available]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Count (bigint): The number of times a tag has been used across posts.
        observed: 1,032 rows, 0% empty, 272 distinct, range 1 .. 7244
      - ExcerptPostId (bigint): The unique identifier of the post that serves as the excerpt or summary for a wiki entry.
        observed: 1,032 rows, 42.2% empty, 596 distinct, range 2331 .. 114058
      - Id (bigint): The unique system-generated identifier for the tag record.
        observed: 1,032 rows, 0% empty, 1,032 distinct, range 1 .. 1869
      - TagName (nvarchar): The text label of the tag used to categorize or classify content.
        observed: 1,032 rows, 0% empty, 1,032 distinct, range 2sls .. z-test
      - WikiPostId (bigint): The unique identifier of the wiki post that a tag is associated with.
        observed: 1,032 rows, 42.2% empty, 596 distinct, range 2254 .. 114057
    joins:
      - target_table: posts
        condition: "LEFT JOIN posts ON tags.WikiPostId = posts.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON tags.ExcerptPostId = posts.Id"
        cardinality: many_to_one
  - table_name: users
    name: "Developer Community Member Accounts"
    type: Physical Table
    measures:
      - id: DownVotes
        expr: "SUM(DownVotes)"
        synonyms: [downvote count, negative votes, votes down]
        desc: "The total number of downvotes the user has cast on posts."
      - id: UpVotes
        expr: "SUM(UpVotes)"
        synonyms: [upvote count, positive votes, votes up]
        desc: "The total number of upvotes the user has cast on posts."
      - id: Views
        expr: "SUM(Views)"
        synonyms: [profile views, view count, page views]
        desc: "The number of times the user's profile has been viewed."
      - id: Reputation
        expr: "SUM(Reputation)"
        synonyms: [reputation score, user points, karma]
        desc: "The numeric reputation score the user has earned through platform contributions."
      - id: total_members
        expr: "COUNT(Id)"
        synonyms: [member count, total users, community size, registered users]
        desc: "Count of registered user accounts in the community."
      - id: total_upvotes
        expr: "SUM(UpVotes)"
        synonyms: [upvotes cast, total up votes]
        desc: "Sum of upvotes cast by all users on posts."
      - id: total_downvotes
        expr: "SUM(DownVotes)"
        synonyms: [downvotes cast, total down votes]
        desc: "Sum of downvotes cast by all users on posts."
      - id: net_votes
        expr: "SUM(UpVotes) - SUM(DownVotes)"
        synonyms: [net vote score, vote balance]
        desc: "Total upvotes minus total downvotes cast by users."
      - id: upvote_to_downvote_ratio
        expr: "CAST(SUM(UpVotes) AS REAL) / NULLIF(SUM(DownVotes), 0)"
        synonyms: [up/down ratio, vote ratio, positivity ratio]
        desc: "Total upvotes divided by total downvotes; returns NULL when no downvotes exist."
      - id: total_profile_views
        expr: "SUM(Views)"
        synonyms: [profile views, total views, profile hits]
        desc: "Sum of profile view counts across all users."
      - id: total_reputation
        expr: "SUM(Reputation)"
        synonyms: [reputation points total, aggregate reputation]
        desc: "Sum of reputation scores earned by all users."
      - id: avg_reputation
        expr: "AVG(Reputation)"
        synonyms: [mean reputation, reputation per member]
        desc: "Average reputation score per registered user."
      - id: avg_profile_views
        expr: "AVG(Views)"
        synonyms: [views per member, mean profile views]
        desc: "Average number of profile views per registered user."
      - id: avg_upvotes_per_member
        expr: "AVG(UpVotes)"
        synonyms: [upvote activity per user, mean upvotes]
        desc: "Average number of upvotes cast per registered user."
      - id: avg_downvotes_per_member
        expr: "AVG(DownVotes)"
        synonyms: [downvote activity per user, mean downvotes]
        desc: "Average number of downvotes cast per registered user."
      - id: users_with_location
        expr: "COUNT(NULLIF(TRIM(Location), ''))"
        synonyms: [located members, profiles with location]
        desc: "Count of users who entered a non-blank location in their profile."
      - id: users_with_about_me
        expr: "COUNT(NULLIF(TRIM(AboutMe), ''))"
        synonyms: [profiles with bio, users with biography]
        desc: "Count of users who provided a non-blank biography."
      - id: users_with_website
        expr: "COUNT(NULLIF(TRIM(WebsiteUrl), ''))"
        synonyms: [profiles with website, users with personal site]
        desc: "Count of users who listed a non-blank website URL."
      - id: users_with_profile_image
        expr: "COUNT(NULLIF(TRIM(ProfileImageUrl), ''))"
        synonyms: [users with avatar, profiles with picture]
        desc: "Count of users who have a non-blank profile image URL."
      - id: users_with_age
        expr: "COUNT(Age)"
        synonyms: [members with age provided, age disclosed count]
        desc: "Count of users who self-reported an age."
      - id: avg_age
        expr: "AVG(Age)"
        synonyms: [mean age, average member age]
        desc: "Average self-reported age in years for users who provided one."
      - id: users_created_2014
        expr: "COUNT(CASE WHEN LEFT(CAST(CreationDate AS TEXT), 4) = '2014' THEN Id END)"
        synonyms: [2014 sign-ups, new members 2014]
        desc: "Count of user accounts created during calendar year 2014."
      - id: users_accessed_2014
        expr: "COUNT(CASE WHEN LEFT(CAST(LastAccessDate AS TEXT), 4) = '2014' THEN Id END)"
        synonyms: [2014 active users, users active in 2014]
        desc: "Count of users whose last access date falls in calendar year 2014."
      - id: high_reputation_members
        expr: "COUNT(CASE WHEN Reputation >= 1000 THEN Id END)"
        synonyms: [power users, top contributors count]
        desc: "Count of users with a reputation score of 1000 or more."
      - id: avg_tenure_days
        expr: "AVG(CAST((JULIANDAY(DATETIME(LastAccessDate)) - JULIANDAY(DATETIME(CreationDate))) AS INTEGER))"
        synonyms: [average membership length, average days active span]
        desc: "Average number of days between account creation and last access."
    dimensions:
      - id: Location
        type: physical
        column: "Location"
        column_in_sql: "Location"
        synonyms: [user location, city, geographic area]
        role: SliceKey
      - id: creation_year
        type: derived
        logic: "YEAR(DATE(DATETIME(CreationDate)))"
        synonyms: [sign-up year, join year, account year]
        role: MeasureCandidate
      - id: creation_month
        type: derived
        logic: "LEFT(CAST(CreationDate AS TEXT), 7)"
        synonyms: [sign-up month, join month, cohort month]
        role: SliceKey
      - id: last_access_year
        type: derived
        logic: "YEAR(DATE(DATETIME(LastAccessDate)))"
        synonyms: [last login year, last active year]
        role: MeasureCandidate
      - id: last_access_month
        type: derived
        logic: "LEFT(CAST(LastAccessDate AS TEXT), 7)"
        synonyms: [last login month, last active month]
        role: SliceKey
      - id: location_clean
        type: derived
        logic: "COALESCE(NULLIF(TRIM(Location), ''), 'Unspecified')"
        synonyms: [member location, geography, city or country]
        role: SliceKey
      - id: has_location
        type: derived
        logic: "CASE WHEN NULLIF(TRIM(Location), '') IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [location provided, location completeness]
        role: SliceKey
      - id: has_about_me
        type: derived
        logic: "CASE WHEN NULLIF(TRIM(AboutMe), '') IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [bio provided, profile bio flag]
        role: SliceKey
      - id: has_website
        type: derived
        logic: "CASE WHEN NULLIF(TRIM(WebsiteUrl), '') IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [website provided, personal site flag]
        role: SliceKey
      - id: has_profile_image
        type: derived
        logic: "CASE WHEN NULLIF(TRIM(ProfileImageUrl), '') IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [avatar provided, picture provided]
        role: SliceKey
      - id: has_age
        type: derived
        logic: "CASE WHEN Age IS NULL THEN 'Not Provided' ELSE 'Provided' END"
        synonyms: [age disclosed, age provided flag]
        role: SliceKey
      - id: reputation_tier
        type: derived
        logic: "CASE WHEN Reputation < 100 THEN 'Under 100' WHEN Reputation < 1000 THEN '100-999' WHEN Reputation < 10000 THEN '1000-9999' ELSE '10000+' END"
        synonyms: [reputation band, reputation level, contributor tier]
        role: SliceKey
      - id: upvote_tier
        type: derived
        logic: "CASE WHEN UpVotes = 0 THEN 'None' WHEN UpVotes < 100 THEN '1-99' WHEN UpVotes < 1000 THEN '100-999' ELSE '1000+' END"
        synonyms: [upvote band, voting activity level]
        role: SliceKey
      - id: views_tier
        type: derived
        logic: "CASE WHEN Views = 0 THEN 'None' WHEN Views < 100 THEN '1-99' WHEN Views < 1000 THEN '100-999' ELSE '1000+' END"
        synonyms: [profile popularity band, view count band]
        role: SliceKey
      - id: tenure_band
        type: derived
        logic: "CASE WHEN CAST((JULIANDAY(DATETIME(LastAccessDate)) - JULIANDAY(DATETIME(CreationDate))) AS INTEGER) < 30 THEN 'Under 30 Days' WHEN CAST((JULIANDAY(DATETIME(LastAccessDate)) - JULIANDAY(DATETIME(CreationDate))) AS INTEGER) < 365 THEN '30 Days to 1 Year' WHEN CAST((JULIANDAY(DATETIME(LastAccessDate)) - JULIANDAY(DATETIME(CreationDate))) AS INTEGER) < 730 THEN '1-2 Years' ELSE '2+ Years' END"
        synonyms: [membership length band, engagement lifespan, tenure group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - AboutMe (nvarchar): The free-text biography or self-description provided by the user in their profile.
        observed: 40,325 rows, 76.7% empty, 9,094 distinct
      - AccountId (bigint): The unique identifier linking the user to their underlying network account across sites.
        observed: 40,325 rows, 0% empty, 40,325 distinct, range -1 .. 5027354
      - Age (bigint) [unit: years]: The age of the user in years, as self-reported in their profile.
        observed: 40,325 rows, 79.4% empty, 70 distinct, unit years
      - CreationDate (nvarchar): The date and time the user account was created, stored as text.
        observed: 40,325 rows, 0% empty, 40,315 distinct, range 2010-07-19 06:55:26.0 .. 2014-09-14 01:01:44.0, format YYYY-MM-DD hh:mm:ss
      - DisplayName (nvarchar): The name the user has chosen to show publicly on the platform.
        observed: 40,325 rows, 0% empty, 34,875 distinct
      - DownVotes (bigint): The total number of downvotes the user has cast on posts.
        observed: 40,325 rows, 0% empty, 76 distinct, range 0 .. 1920
      - Id (bigint): The unique system-generated identifier for each user record.
        observed: 40,325 rows, 0% empty, 40,325 distinct, range -1 .. 55747
      - LastAccessDate (nvarchar): The date and time the user last accessed the platform, stored as text.
        observed: 40,325 rows, 0% empty, 40,287 distinct, range 2010-07-19 06:55:26.0 .. 2014-09-14 03:05:57.0, format YYYY-MM-DD hh:mm:ss
      - Location (nvarchar): The geographic location the user has entered in their profile, such as a city or country.
        observed: 40,325 rows, 71% empty, 2,421 distinct
      - ProfileImageUrl (nvarchar): The web address of the user's profile picture.
        observed: 40,325 rows, 59.1% empty, 13,115 distinct
      - Reputation (bigint): The numeric reputation score the user has earned through platform contributions.
        observed: 40,325 rows, 0% empty, 965 distinct, range 1 .. 87393
      - UpVotes (bigint): The total number of upvotes the user has cast on posts.
        observed: 40,325 rows, 0% empty, 332 distinct, range 0 .. 11442
      - Views (bigint): The number of times the user's profile has been viewed.
        observed: 40,325 rows, 0% empty, 362 distinct, range 0 .. 20932
      - WebsiteUrl (nvarchar): The web address of the user's personal or professional website, as listed in their profile.
        observed: 40,325 rows, 79.9% empty, 7,780 distinct
    joins:
      - target_table: votes
        condition: "LEFT JOIN votes ON users.Id = votes.UserId"
        cardinality: many_to_one
      - target_table: comments
        condition: "LEFT JOIN comments ON users.Id = comments.UserId"
        cardinality: many_to_one
      - target_table: badges
        condition: "LEFT JOIN badges ON users.Id = badges.UserId"
        cardinality: many_to_one
      - target_table: postHistory
        condition: "LEFT JOIN postHistory ON users.Id = postHistory.UserId"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON users.Id = posts.OwnerUserId"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON users.Id = posts.LastEditorUserId"
        cardinality: many_to_one
  - table_name: votes
    name: "Community Content Voting Activity"
    type: Physical Table
    measures:
      - id: BountyAmount
        expr: "SUM(BountyAmount)"
        synonyms: [bounty value, reward amount, bounty points]
        desc: "The reputation points offered as a bounty on a post, awarded to the answer that earns the bounty."
      - id: total_votes
        expr: "COUNT(Id)"
        synonyms: [vote volume, total vote count, number of votes]
        desc: "Count of all vote records in the table."
      - id: votes_with_user
        expr: "COUNT(UserId)"
        synonyms: [attributed votes, user-linked votes]
        desc: "Count of vote records that have a recorded UserId."
      - id: distinct_voters
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique voters, active voters, distinct users]
        desc: "Number of unique users who cast at least one attributed vote."
      - id: votes_per_voter
        expr: "COUNT(UserId) * 1.0 / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [votes per user, voter intensity, average user vote activity]
        desc: "Attributed votes divided by distinct voters, indicating how many votes an average attributed user cast."
      - id: distinct_posts_voted
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with votes, unique posts engaged, voted post count]
        desc: "Number of unique posts (questions or answers) that received at least one vote record."
      - id: votes_per_post
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [engagement rate per post, average post votes, votes density]
        desc: "Total vote records divided by distinct posts voted on, indicating average engagement intensity per post."
      - id: upvote_count
        expr: "SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END)"
        synonyms: [upvotes, positive votes, approvals]
        desc: "Number of upvotes (VoteTypeId 2), approving a post's content."
      - id: downvote_count
        expr: "SUM(CASE WHEN VoteTypeId = 3 THEN 1 ELSE 0 END)"
        synonyms: [downvotes, negative votes, disapprovals]
        desc: "Number of downvotes (VoteTypeId 3), signalling disapproval of a post."
      - id: net_vote_score
        expr: "SUM(CASE WHEN VoteTypeId = 2 THEN 1 WHEN VoteTypeId = 3 THEN -1 ELSE 0 END)"
        synonyms: [net sentiment, approval balance, net feedback score]
        desc: "Upvotes minus downvotes, representing the net approval balance."
      - id: approval_rate
        expr: "SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END) * 1.0 / NULLIF(SUM(CASE WHEN VoteTypeId IN (2, 3) THEN 1 ELSE 0 END), 0)"
        synonyms: [positive feedback ratio, upvote share, sentiment ratio]
        desc: "Share of feedback votes that are upvotes, calculated as upvotes divided by upvotes plus downvotes."
      - id: favorite_count
        expr: "SUM(CASE WHEN VoteTypeId = 5 THEN 1 ELSE 0 END)"
        synonyms: [bookmarks, saves, favorites]
        desc: "Number of favorite actions (VoteTypeId 5), saving a post for later reference."
      - id: accepted_answer_count
        expr: "SUM(CASE WHEN VoteTypeId = 1 THEN 1 ELSE 0 END)"
        synonyms: [accepted answers, answer acceptances, solved marks]
        desc: "Number of accepted-answer marks (VoteTypeId 1) set by original askers."
      - id: bounty_started_count
        expr: "SUM(CASE WHEN VoteTypeId = 8 THEN 1 ELSE 0 END)"
        synonyms: [bounties offered, bounty starts, reward postings]
        desc: "Number of bounty-start events (VoteTypeId 8) where reputation points are offered on a post."
      - id: bounty_closed_count
        expr: "SUM(CASE WHEN VoteTypeId = 9 THEN 1 ELSE 0 END)"
        synonyms: [bounties awarded, bounty closures, completed bounties]
        desc: "Number of bounty-close events (VoteTypeId 9) where reward points are awarded to an answer."
      - id: total_bounty_points
        expr: "SUM(BountyAmount)"
        synonyms: [bounty points, reputation offered, total reward points]
        desc: "Sum of reputation points offered as bounties across vote records."
      - id: average_bounty_amount
        expr: "AVG(BountyAmount)"
        synonyms: [mean bounty, average reward points, typical bounty size]
        desc: "Average reputation points per vote record that carries a bounty amount, ignoring empty values."
      - id: bounty_record_count
        expr: "SUM(CASE WHEN BountyAmount > 0 THEN 1 ELSE 0 END)"
        synonyms: [bounty votes, bounty-bearing records, bounties]
        desc: "Count of vote records with a bounty amount greater than zero."
      - id: deletion_count
        expr: "SUM(CASE WHEN VoteTypeId = 10 THEN 1 ELSE 0 END)"
        synonyms: [post removals, deleted posts, moderation deletions]
        desc: "Number of post deletion events (VoteTypeId 10) removing a post from public view."
      - id: undeletion_count
        expr: "SUM(CASE WHEN VoteTypeId = 11 THEN 1 ELSE 0 END)"
        synonyms: [post restorations, restored posts, moderation undeletions]
        desc: "Number of undeletion events (VoteTypeId 11) restoring a previously deleted post."
      - id: other_vote_type_count
        expr: "SUM(CASE WHEN NOT VoteTypeId IN (1, 2, 3, 5, 8, 9, 10, 11) THEN 1 ELSE 0 END)"
        synonyms: [unclassified votes, other vote events, miscellaneous votes]
        desc: "Number of vote records whose VoteTypeId is not one of the individually described codes (1, 2, 3, 5, 8, 9, 10, 11)."
    dimensions:
      - id: VoteTypeId
        type: physical
        column: "VoteTypeId"
        column_in_sql: "VoteTypeId"
        synonyms: [vote type code, vote category, vote kind]
        role: MeasureCandidate
      - id: vote_type_name
        type: derived
        logic: "CASE WHEN VoteTypeId = 2 THEN 'Upvote' WHEN VoteTypeId = 3 THEN 'Downvote' WHEN VoteTypeId = 5 THEN 'Favorite' WHEN VoteTypeId = 1 THEN 'Accepted Answer' WHEN VoteTypeId = 8 THEN 'Bounty Started' WHEN VoteTypeId = 9 THEN 'Bounty Closed' WHEN VoteTypeId = 11 THEN 'Undeletion' WHEN VoteTypeId = 10 THEN 'Deletion' ELSE 'Other' END"
        synonyms: [vote category, vote kind, vote action]
        role: SliceKey
      - id: vote_type_group
        type: derived
        logic: "CASE WHEN VoteTypeId IN (2, 3) THEN 'Feedback' WHEN VoteTypeId = 5 THEN 'Engagement' WHEN VoteTypeId = 1 THEN 'Answer Status' WHEN VoteTypeId IN (8, 9) THEN 'Bounty' WHEN VoteTypeId IN (10, 11) THEN 'Moderation' ELSE 'Other' END"
        synonyms: [vote family, activity group, vote category group]
        role: SliceKey
      - id: vote_sentiment
        type: derived
        logic: "CASE WHEN VoteTypeId = 2 THEN 'Positive' WHEN VoteTypeId = 3 THEN 'Negative' ELSE 'Neutral' END"
        synonyms: [feedback sentiment, approval direction, vote polarity]
        role: SliceKey
      - id: vote_date
        type: derived
        logic: "DATE(CreationDate)"
        synonyms: [creation date, vote day, activity date]
        role: TimeIndex
      - id: vote_month
        type: derived
        logic: "SUBSTRING(CreationDate, 1, 7)"
        synonyms: [vote period, monthly bucket, year-month]
        role: SliceKey
      - id: vote_year
        type: derived
        logic: "SUBSTRING(CreationDate, 1, 4)"
        synonyms: [year, vote annual period, calendar year]
        role: SliceKey
      - id: vote_day_of_week
        type: derived
        logic: "STRFTIME('%A', CAST(DATE(CreationDate) AS TIMESTAMP))"
        synonyms: [weekday, day name, weekly pattern]
        role: SliceKey
      - id: user_attribution
        type: derived
        logic: "CASE WHEN UserId IS NULL THEN 'No User Recorded' ELSE 'Attributed' END"
        synonyms: [user presence, voter attribution, has user]
        role: SliceKey
      - id: bounty_amount_band
        type: derived
        logic: "CASE WHEN BountyAmount IS NULL OR BountyAmount = 0 THEN 'No Bounty' WHEN BountyAmount BETWEEN 1 AND 49 THEN 'Small (1-49)' WHEN BountyAmount BETWEEN 50 AND 99 THEN 'Medium (50-99)' WHEN BountyAmount BETWEEN 100 AND 199 THEN 'Large (100-199)' WHEN BountyAmount = 200 THEN 'Maximum (200)' ELSE 'Other' END"
        synonyms: [bounty size band, reward tier, bounty bucket]
        role: SliceKey
      - id: has_bounty
        type: derived
        logic: "CASE WHEN BountyAmount > 0 THEN 'Bounty' ELSE 'No Bounty' END"
        synonyms: [bounty flag, bounty indicator, is bounty]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - BountyAmount (bigint): The reputation points offered as a bounty on a post, awarded to the answer that earns the bounty.
        observed: 38,930 rows, 99.7% empty, 6 distinct, range 0 .. 200
        values: '50' (53) = Bounty of 50 reputation points offered; '100' (30) = Bounty of 100 reputation points offered; '25' (12) = Bounty of 25 reputation points offered; '150' (3) = Bounty of 150 reputation points offered; '0' (2) = No reputation bounty offered; '200' (1) = Bounty of 200 reputation points offered
      - CreationDate (nvarchar): The date and time when the record was created, stored as a text string.
        observed: 38,930 rows, 0% empty, 287 distinct, range 2010-07-19 .. 2011-05-01, format YYYY-MM-DD
      - Id (bigint): The unique primary key identifying each individual record in the table.
        observed: 38,930 rows, 0% empty, 38,930 distinct, range 1 .. 43538
      - PostId (bigint): The unique identifier of the post (question or answer) associated with the record.
        observed: 38,930 rows, 0% empty, 8,584 distinct, range 1 .. 16921
      - UserId (bigint): The unique identifier of the user associated with the record.
        observed: 38,930 rows, 91.2% empty, 509 distinct, range 5 .. 11954
      - VoteTypeId (bigint): The code identifying the category of vote cast, such as upvote, downvote, or accepted answer.
        observed: 38,930 rows, 0% empty, 10 distinct, range 1 .. 16
        values: '2' (33,323) = Upvote on a post, approving its content; '5' (3,365) = Favorite, saving a post for later reference; '1' (1,451) = Accepted answer, marked by the original asker; '3' (444) = Downvote on a post, signalling disapproval; '16' (111); '15' (72); '8' (60) = Bounty started, reward points offered on a post; '9' (59) = Bounty closed, reward points awarded to an answer; '11' (44) = Undeletion, restoring a previously deleted post; '10' (1) = Deletion, removing a post from public view
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON votes.UserId = users.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON votes.PostId = posts.Id"
        cardinality: many_to_one
