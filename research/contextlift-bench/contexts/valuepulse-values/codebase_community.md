semantic_models:
  - table_name: badges
    name: "Community Member Badge Awards"
    type: Physical Table
    measures:
      - id: total_badges_awarded
        expr: "COUNT(Id)"
        synonyms: [badge count, total awards, badges issued, recognition events]
        desc: "Count of badge award records. Each row is one recognition event."
      - id: distinct_badge_recipients
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique recipients, users with badges, badged users, unique badge earners]
        desc: "Count of unique users who have received at least one badge."
      - id: distinct_badge_types
        expr: "COUNT(DISTINCT Name)"
        synonyms: [unique badges, badge variety, number of badge names]
        desc: "Count of unique badge names awarded across the dataset."
      - id: avg_badges_per_recipient
        expr: "CAST(COUNT(Id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [badges per user, average awards per member, badge depth]
        desc: "Mean number of badge awards per distinct recipient, calculated as total awards divided by unique recipients."
      - id: badges_awarded_last_30_days
        expr: "SUM(CASE WHEN DATETIME(\"Date\") >= DATE(CURRENT_TIMESTAMP, '-30 DAY') THEN 1 ELSE 0 END)"
        synonyms: [recent badges, last month badges, 30-day badge volume]
        desc: "Count of badge awards with a parsed date within the 30 days before the current date."
      - id: first_badge_awards
        expr: "SUM(CASE WHEN ROW_NUMBER() OVER (PARTITION BY UserId ORDER BY DATETIME(\"Date\"), Id) = 1 THEN 1 ELSE 0 END)"
        synonyms: [first-time badges, initial milestones, onboarding badges]
        desc: "Count of awards that are the earliest badge received by that user, a proxy for onboarding recognition or first milestone."
    dimensions:
      - id: badge_name
        type: derived
        logic: "Name"
        synonyms: [badge, badge type, recognition name, award name]
        role: SliceKey
      - id: award_date
        type: derived
        logic: "DATE(DATETIME(\"Date\"))"
        synonyms: [date awarded, badge date, recognition date]
        role: TimeIndex
      - id: award_year
        type: derived
        logic: "YEAR(DATE(DATETIME(\"Date\")))"
        synonyms: [year awarded, badge year]
        role: MeasureCandidate
      - id: award_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(DATETIME(\"Date\"))), '-Q', EXTRACT(quarter FROM DATETIME(\"Date\")))"
        synonyms: [quarter awarded, badge quarter, calendar quarter]
        role: SliceKey
      - id: award_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', DATETIME(\"Date\"))"
        synonyms: [month awarded, monthly period, badge month]
        role: SliceKey
      - id: award_weekday
        type: derived
        logic: "STRFTIME('%A', CAST(DATETIME(\"Date\") AS TIMESTAMP))"
        synonyms: [day of week, weekday awarded]
        role: SliceKey
      - id: award_hour
        type: derived
        logic: "EXTRACT(hour FROM DATETIME(\"Date\"))"
        synonyms: [hour awarded, time of day]
        role: MeasureCandidate
      - id: time_of_day_band
        type: derived
        logic: "CASE WHEN EXTRACT(hour FROM DATETIME(\"Date\")) BETWEEN 0 AND 5 THEN 'Overnight' WHEN EXTRACT(hour FROM DATETIME(\"Date\")) BETWEEN 6 AND 11 THEN 'Morning' WHEN EXTRACT(hour FROM DATETIME(\"Date\")) BETWEEN 12 AND 17 THEN 'Afternoon' ELSE 'Evening' END"
        synonyms: [daypart, time band, part of day]
        role: SliceKey
      - id: is_first_badge
        type: derived
        logic: "CASE WHEN ROW_NUMBER() OVER (PARTITION BY UserId ORDER BY DATETIME(\"Date\"), Id) = 1 THEN 'First Badge' ELSE 'Subsequent Badge' END"
        synonyms: [first award flag, new member milestone, badge sequence]
        role: SliceKey
      - id: user_id
        type: derived
        logic: "UserId"
        synonyms: [member ID, account ID, recipient ID]
        role: MeasureCandidate
      - id: badge_record_id
        type: derived
        logic: "Id"
        synonyms: [award ID, record key, badge ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Date (nvarchar): The calendar date associated with the record, stored as text rather than a native date type.
      - Id (bigint): The unique system-generated identifier for the record.
      - Name (nvarchar): The textual name of the person or entity associated with the record.
      - UserId (bigint): The unique identifier of the user associated with the record.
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
        desc: "Total number of comment records."
      - id: distinct_commenters
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique commenters, active commenters, unique users commenting]
        desc: "Number of unique users who posted at least one comment."
      - id: distinct_posts_commented
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [discussed posts, unique posts commented, posts with discussion]
        desc: "Number of unique posts that received at least one comment."
      - id: total_score
        expr: "SUM(Score)"
        synonyms: [total votes, net comment score, sum of scores]
        desc: "Sum of net community vote scores across all comments."
      - id: average_score
        expr: "AVG(CAST(Score AS REAL))"
        synonyms: [mean score, avg comment rating, average vote score]
        desc: "Mean net vote score per comment."
      - id: max_score
        expr: "MAX(Score)"
        synonyms: [top comment score, peak score, highest rated comment score]
        desc: "Highest net vote score received by any single comment."
      - id: comments_per_commenter
        expr: "CAST(COUNT(Id) AS REAL) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [comment frequency, average comments per user, engagement per contributor]
        desc: "Average number of comments per distinct commenting user."
      - id: comments_per_post
        expr: "CAST(COUNT(Id) AS REAL) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [discussion depth, average thread size, comments per thread]
        desc: "Average number of comments per post that has at least one comment."
      - id: average_comment_length
        expr: "AVG(CAST(LENGTH(CAST(Text AS TEXT)) AS REAL))"
        synonyms: [avg text length, mean comment size, average character count]
        desc: "Average character length of comment text."
      - id: negative_score_comment_count
        expr: "SUM(CASE WHEN Score < 0 THEN 1 ELSE 0 END)"
        synonyms: [downvoted comments, poorly rated comments]
        desc: "Number of comments with a net score below zero."
      - id: positive_score_share
        expr: "CAST(SUM(CASE WHEN Score > 0 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(Score), 0)"
        synonyms: [upvoted share, percent positive comments, positive rating rate]
        desc: "Proportion of comments with a net score above zero."
      - id: anonymous_comment_count
        expr: "SUM(CASE WHEN UserId IS NULL THEN 1 ELSE 0 END)"
        synonyms: [comments without user, unattributed comments]
        desc: "Number of comments with no associated UserId."
    dimensions:
      - id: creation_timestamp
        type: derived
        logic: "STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f')"
        synonyms: [comment date, posted at, created on, comment time]
        role: TimeIndex
      - id: creation_year
        type: derived
        logic: "YEAR(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f')))"
        synonyms: [year, comment year]
        role: MeasureCandidate
      - id: creation_month_start
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))), MONTH(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))), 1)"
        synonyms: [month, comment month, monthly period]
        role: TimeIndex
      - id: creation_day_of_week
        type: derived
        logic: "STRFTIME('%A', CAST(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f') AS TIMESTAMP))"
        synonyms: [weekday, comment weekday]
        role: SliceKey
      - id: creation_hour
        type: derived
        logic: "EXTRACT(HOUR FROM STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))"
        synonyms: [hour of day, posting hour]
        role: MeasureCandidate
      - id: user_type
        type: derived
        logic: "CASE WHEN UserId IS NULL THEN 'Anonymous' ELSE 'Registered' END"
        synonyms: [commenter type, account status, user category]
        role: SliceKey
      - id: score_band
        type: derived
        logic: "CASE WHEN Score < 0 THEN 'Negative' WHEN Score = 0 THEN 'Neutral' WHEN Score BETWEEN 1 AND 4 THEN 'Low Positive' WHEN Score >= 5 THEN 'High Positive' ELSE 'Unknown' END"
        synonyms: [rating band, vote tier, score category]
        role: SliceKey
      - id: comment_length_band
        type: derived
        logic: "CASE WHEN LENGTH(CAST(Text AS TEXT)) IS NULL THEN 'Unknown' WHEN LENGTH(CAST(Text AS TEXT)) < 100 THEN 'Short' WHEN LENGTH(CAST(Text AS TEXT)) < 500 THEN 'Medium' WHEN LENGTH(CAST(Text AS TEXT)) < 1000 THEN 'Long' ELSE 'Very Long' END"
        synonyms: [comment size, text length category, verbosity band]
        role: SliceKey
      - id: commenter_display_name
        type: derived
        logic: "UserDisplayName"
        synonyms: [username, display name, commenter name, user name]
        role: SliceKey
      - id: user_id
        type: derived
        logic: "UserId"
        synonyms: [commenter id, account id, member id]
        role: MeasureCandidate
      - id: post_id
        type: derived
        logic: "PostId"
        synonyms: [thread id, parent post id, content id]
        role: MeasureCandidate
      - id: comment_id
        type: derived
        logic: "Id"
        synonyms: [record id, primary key, comment key]
        role: MeasureCandidate
      - id: score_direction
        type: derived
        logic: "CASE WHEN Score > 0 THEN 'Upvoted' WHEN Score < 0 THEN 'Downvoted' WHEN Score = 0 THEN 'Unvoted' ELSE 'Unknown' END"
        synonyms: [vote direction, sentiment direction, rating sign]
        role: SliceKey
      - id: has_text_content
        type: derived
        logic: "CASE WHEN Text IS NULL OR LENGTH(CAST(LTRIM(RTRIM(Text)) AS TEXT)) = 0 THEN 'No' ELSE 'Yes' END"
        synonyms: [has body, non-empty comment flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - CreationDate (nvarchar): The date and time when the record was originally created, stored as text.
      - Id (bigint): The unique system-generated primary key for the record.
      - PostId (bigint): The unique identifier of the post to which the record belongs or relates.
      - Score (bigint): The net numeric rating of the record based on community votes.
      - Text (nvarchar): The free-form body content submitted by the user, such as a post or comment.
      - UserDisplayName (nvarchar): The public name a user has chosen to show alongside their activity.
      - UserId (bigint): The unique system identifier of the user who created the record.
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
      - id: total_history_events
        expr: "COUNT(Id)"
        synonyms: [total events, history record count, revision event count]
        desc: "Count of all post history event records."
      - id: distinct_revisions
        expr: "COUNT(DISTINCT RevisionGUID)"
        synonyms: [revision count, unique revisions, number of revisions]
        desc: "Count of unique revisions, where each RevisionGUID groups the history records of a single revision."
      - id: posts_with_history
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [distinct posts edited, posts with revisions, active posts]
        desc: "Count of distinct posts that have at least one history event."
      - id: distinct_editors
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique editors, active editors, distinct contributors]
        desc: "Count of distinct users who performed at least one post history action."
      - id: avg_revisions_per_post
        expr: "COUNT(DISTINCT RevisionGUID) * 1.0 / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [revisions per post, avg edits per post, revision intensity]
        desc: "Average number of distinct revisions per post that has history."
      - id: avg_events_per_post
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [events per post, history depth per post]
        desc: "Average number of history event records per post that has history."
      - id: title_edit_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (1, 4, 7) THEN 1 ELSE 0 END)"
        synonyms: [title changes, title revisions, title updates]
        desc: "Count of events that set or change a post title, including initial title, title edits, and title rollbacks."
      - id: body_edit_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (2, 5, 8) THEN 1 ELSE 0 END)"
        synonyms: [body changes, content edits, body revisions]
        desc: "Count of events that set or change post body content, including initial body, body edits, and body rollbacks."
      - id: tag_edit_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (3, 6, 9) THEN 1 ELSE 0 END)"
        synonyms: [tag changes, tagging events, tag updates]
        desc: "Count of events that set or change post tags, including initial tags, tag edits, and tag rollbacks."
      - id: rollback_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (7, 8, 9) THEN 1 ELSE 0 END)"
        synonyms: [reverts, rollbacks, reverted edits]
        desc: "Count of events that revert title, body, or tags to a previous version."
      - id: post_closed_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 10 THEN 1 ELSE 0 END)"
        synonyms: [closures, closed posts, close actions]
        desc: "Count of events where a post was closed."
      - id: post_reopened_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 11 THEN 1 ELSE 0 END)"
        synonyms: [reopenings, reopened posts, reopen actions]
        desc: "Count of events where a closed post was reopened."
      - id: moderation_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (10, 11, 12, 13, 14, 15, 19, 20) THEN 1 ELSE 0 END)"
        synonyms: [moderation workload, mod actions, moderator activity]
        desc: "Count of moderation-related events such as close, reopen, delete, undelete, lock, unlock, protect, and unprotect."
      - id: moderation_share_pct
        expr: "100.0 * SUM(CASE WHEN PostHistoryTypeId IN (10, 11, 12, 13, 14, 15, 19, 20) THEN 1 ELSE 0 END) / NULLIF(COUNT(Id), 0)"
        synonyms: [moderation percentage, mod activity share]
        desc: "Percentage of all history events that are moderation-related."
      - id: events_with_comment
        expr: "SUM(CASE WHEN LTRIM(RTRIM(Comment)) <> '' THEN 1 ELSE 0 END)"
        synonyms: [commented edits, events with reason, annotated events]
        desc: "Count of history events that include a non-blank explanatory comment."
      - id: comment_rate_pct
        expr: "100.0 * SUM(CASE WHEN LTRIM(RTRIM(Comment)) <> '' THEN 1 ELSE 0 END) / NULLIF(COUNT(Id), 0)"
        synonyms: [comment coverage, documented change rate]
        desc: "Percentage of history events that include a non-blank comment explaining the change."
      - id: avg_text_length
        expr: "AVG(CAST(LENGTH(CAST(Text AS TEXT)) AS REAL(18, 2)))"
        synonyms: [average content length, avg post length, mean text size]
        desc: "Average character length of the content recorded in the Text column at each history event."
    dimensions:
      - id: PostHistoryTypeId
        type: physical
        column: "PostHistoryTypeId"
        column_in_sql: "PostHistoryTypeId"
        synonyms: [history type code, change type, event type ID]
        role: MeasureCandidate
      - id: event_type_name
        type: derived
        logic: "CASE PostHistoryTypeId WHEN 1 THEN 'Initial Title' WHEN 2 THEN 'Initial Body' WHEN 3 THEN 'Initial Tags' WHEN 4 THEN 'Title Edit' WHEN 5 THEN 'Body Edit' WHEN 6 THEN 'Tags Edit' WHEN 7 THEN 'Title Rollback' WHEN 8 THEN 'Body Rollback' WHEN 9 THEN 'Tags Rollback' WHEN 10 THEN 'Post Closed' WHEN 11 THEN 'Post Reopened' WHEN 12 THEN 'Post Deleted' WHEN 13 THEN 'Post Undeleted' WHEN 14 THEN 'Post Locked' WHEN 15 THEN 'Post Unlocked' WHEN 16 THEN 'Community Owned' WHEN 17 THEN 'Post Migrated' WHEN 18 THEN 'Question Merged' WHEN 19 THEN 'Question Protected' WHEN 20 THEN 'Question Unprotected' WHEN 21 THEN 'Post Pushed to Meta' WHEN 22 THEN 'Question Unlinked' WHEN 24 THEN 'Suggested Edit Applied' ELSE 'Other' END"
        synonyms: [event type, change type, history type, edit type]
        role: SliceKey
      - id: event_category
        type: derived
        logic: "CASE WHEN PostHistoryTypeId IN (1, 4, 7) THEN 'Title' WHEN PostHistoryTypeId IN (2, 5, 8) THEN 'Body' WHEN PostHistoryTypeId IN (3, 6, 9) THEN 'Tags' WHEN PostHistoryTypeId IN (10, 11, 12, 13, 14, 15, 19, 20) THEN 'Status' ELSE 'Other' END"
        synonyms: [change category, event group, change group]
        role: SliceKey
      - id: is_moderation_event
        type: derived
        logic: "CASE WHEN PostHistoryTypeId IN (10, 11, 12, 13, 14, 15, 19, 20) THEN 'Yes' ELSE 'No' END"
        synonyms: [moderation flag, mod action indicator]
        role: SliceKey
      - id: is_rollback
        type: derived
        logic: "CASE WHEN PostHistoryTypeId IN (7, 8, 9) THEN 'Yes' ELSE 'No' END"
        synonyms: [revert flag, rollback indicator]
        role: SliceKey
      - id: event_timestamp
        type: derived
        logic: "CAST(CreationDate AS TIMESTAMP)"
        synonyms: [change timestamp, event datetime, revision time]
        role: Dimension
      - id: event_date
        type: derived
        logic: "DATE(CAST(CreationDate AS TIMESTAMP))"
        synonyms: [change date, revision date, edit date]
        role: TimeIndex
      - id: event_year
        type: derived
        logic: "YEAR(DATE(CAST(CreationDate AS TIMESTAMP)))"
        synonyms: [year, edit year]
        role: MeasureCandidate
      - id: event_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', CAST(CreationDate AS TIMESTAMP))"
        synonyms: [year month, monthly period, edit month]
        role: SliceKey
      - id: has_comment
        type: derived
        logic: "CASE WHEN LTRIM(RTRIM(Comment)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [has reason, commented flag, has explanation]
        role: SliceKey
      - id: editor_name
        type: derived
        logic: "COALESCE(UserDisplayName, 'Unknown')"
        synonyms: [user name, contributor name, display name]
        role: SliceKey
      - id: actor_type
        type: derived
        logic: "CASE WHEN UserId IS NULL THEN 'Unattributed' ELSE 'User' END"
        synonyms: [user type, account type, attribution]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Comment (nvarchar): Free-text note the user entered to explain the reason for the post history change.
      - CreationDate (nvarchar): The date and time when the post history event occurred, stored as text rather than a native date type.
      - Id (bigint): The unique primary key identifying each post history record.
      - PostHistoryTypeId (bigint): A code indicating the type of change recorded, such as title edit, body edit, or tag change.
        values: '2' (91,974) = Initial post body text; '5' (69,413) = Post body edited; '3' (42,921) = Initial post tags; '1' (42,909) = Initial post title; '4' (16,008) = Post title edited; '6' (12,731) = Post tags edited; '25' (10,320); '24' (7,017) = Suggested edit approved and applied; '16' (2,193) = Post converted to community-owned; '10' (1,798) = Post closed; '36' (1,476); '33' (1,215); '34' (1,043); '13' (470) = Post restored from deletion; '12' (467) = Post deleted; '38' (274); '14' (219) = Post locked against edits; '11' (189) = Post reopened; '8' (174) = Body reverted to earlier version; '37' (84); '35' (79); '7' (49) = Title reverted to earlier version; '15' (49) = Post unlocked for edits; '19' (45); '9' (38) = Tags reverted to earlier version
      - PostId (bigint): The unique identifier of the post to which the history event applies.
      - RevisionGUID (nvarchar): A globally unique identifier that groups the history records belonging to a single revision.
      - Text (nvarchar): The content of the post at the time of this history event, such as a post body, title, or tags.
      - UserDisplayName (nvarchar): The public name shown for the user who made the post history change.
      - UserId (bigint): The unique identifier of the user who performed the post history action.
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
        expr: "COUNT(*)"
        synonyms: [total links, link count, number of post links]
        desc: "Count of all post link records."
      - id: distinct_source_posts
        expr: "COUNT(DISTINCT \"PostId\")"
        synonyms: [posts with links, linking posts, unique source posts]
        desc: "Count of unique source posts that contain at least one link."
      - id: distinct_related_posts
        expr: "COUNT(DISTINCT \"RelatedPostId\")"
        synonyms: [linked-to posts, target posts, unique related posts]
        desc: "Count of unique posts that are targets of at least one link."
      - id: duplicate_link_count
        expr: "SUM(CASE WHEN \"LinkTypeId\" = 3 THEN 1 ELSE 0 END)"
        synonyms: [duplicate questions, duplicate links, marked duplicates]
        desc: "Number of links whose LinkTypeId indicates a duplicate relationship (LinkTypeId = 3)."
      - id: related_link_count
        expr: "SUM(CASE WHEN \"LinkTypeId\" = 1 THEN 1 ELSE 0 END)"
        synonyms: [related questions, related links, see also links]
        desc: "Number of links whose LinkTypeId indicates a related (non-duplicate) relationship (LinkTypeId = 1)."
      - id: duplicate_link_rate
        expr: "CAST(SUM(CASE WHEN \"LinkTypeId\" = 3 THEN 1.0 ELSE 0.0 END) AS REAL(18, 4)) / NULLIF(COUNT(*), 0)"
        synonyms: [duplicate percentage, duplicate ratio, duplicate share]
        desc: "Share of all post links that are duplicate links."
      - id: links_per_source_post
        expr: "CAST(COUNT(*) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT \"PostId\"), 0)"
        synonyms: [average links per post, link density, links per linking post]
        desc: "Average number of links created per source post that contains at least one link."
      - id: distinct_link_type_count
        expr: "COUNT(DISTINCT \"LinkTypeId\")"
        synonyms: [link type variety, number of link types]
        desc: "Number of distinct link type codes present in the data."
      - id: self_link_count
        expr: "SUM(CASE WHEN \"PostId\" = \"RelatedPostId\" THEN 1 ELSE 0 END)"
        synonyms: [self-referencing links, circular links, invalid links]
        desc: "Number of links where the source post and related post are the same post, a data quality indicator."
      - id: recent_link_count_30_days
        expr: "SUM(CASE WHEN CAST(\"CreationDate\" AS TIMESTAMP) >= DATE(CURRENT_TIMESTAMP, '-30 DAY') THEN 1 ELSE 0 END)"
        synonyms: [recent links, new links last month, links past 30 days]
        desc: "Number of post links created within the last 30 days relative to the current date."
      - id: earliest_link_date
        expr: "MIN(CAST(\"CreationDate\" AS TIMESTAMP))"
        synonyms: [first link date, minimum creation date]
        desc: "Earliest creation date and time among post links."
      - id: latest_link_date
        expr: "MAX(CAST(\"CreationDate\" AS TIMESTAMP))"
        synonyms: [last link date, maximum creation date, most recent link]
        desc: "Most recent creation date and time among post links."
    dimensions:
      - id: LinkTypeId
        type: physical
        column: "LinkTypeId"
        column_in_sql: "LinkTypeId"
        synonyms: [link type code, relationship type, link category]
        role: MeasureCandidate
      - id: link_id
        type: derived
        logic: "\"Id\""
        synonyms: [post link id, link key]
        role: MeasureCandidate
      - id: source_post_id
        type: derived
        logic: "\"PostId\""
        synonyms: [linking post id, from post id, origin post id]
        role: MeasureCandidate
      - id: related_post_id
        type: derived
        logic: "\"RelatedPostId\""
        synonyms: [target post id, linked post id, to post id]
        role: MeasureCandidate
      - id: link_type_id
        type: derived
        logic: "\"LinkTypeId\""
        synonyms: [relationship code, link code]
        role: MeasureCandidate
      - id: link_type_name
        type: derived
        logic: "CASE WHEN \"LinkTypeId\" = 1 THEN 'Related' WHEN \"LinkTypeId\" = 3 THEN 'Duplicate' ELSE 'Other' END"
        synonyms: [relationship type, link category, type of link]
        role: SliceKey
      - id: is_duplicate_link
        type: derived
        logic: "CASE WHEN \"LinkTypeId\" = 3 THEN 'Duplicate' ELSE 'Non-Duplicate' END"
        synonyms: [duplicate flag, duplicate status, duplicate group]
        role: SliceKey
      - id: is_self_link
        type: derived
        logic: "CASE WHEN \"PostId\" = \"RelatedPostId\" THEN 'Self Link' ELSE 'Cross-Post Link' END"
        synonyms: [self reference flag, circular link flag, data quality flag]
        role: SliceKey
      - id: creation_datetime
        type: derived
        logic: "CAST(\"CreationDate\" AS TIMESTAMP)"
        synonyms: [link timestamp, created at, link date and time]
        role: TimeIndex
      - id: creation_date
        type: derived
        logic: "DATE(CAST(\"CreationDate\" AS TIMESTAMP))"
        synonyms: [link date, day created]
        role: TimeIndex
      - id: creation_year
        type: derived
        logic: "YEAR(DATE(CAST(\"CreationDate\" AS TIMESTAMP)))"
        synonyms: [link year, year created]
        role: MeasureCandidate
      - id: creation_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', CAST(\"CreationDate\" AS TIMESTAMP))"
        synonyms: [link month, monthly period, year month]
        role: SliceKey
      - id: creation_quarter
        type: derived
        logic: "CAST(YEAR(DATE(CAST(\"CreationDate\" AS TIMESTAMP))) AS TEXT(4)) + '-Q' + CAST(EXTRACT(QUARTER FROM CAST(\"CreationDate\" AS TIMESTAMP)) AS TEXT(1))"
        synonyms: [link quarter, quarterly period]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - CreationDate (nvarchar): The date and time when the post link was created, stored as text rather than a native date type.
      - Id (bigint): The unique system-generated identifier for each post link record.
      - LinkTypeId (bigint): Code indicating the kind of relationship between two linked posts, such as a related link or a duplicate link.
        values: '1' (10,186) = Related link between two posts, not a duplicate; '3' (916) = Duplicate link marking one question as a duplicate
      - PostId (bigint): The unique identifier of the source post that contains the link.
      - RelatedPostId (bigint): The unique identifier of the post that the source post is linked to.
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
        synonyms: [post count, content volume, number of posts]
        desc: "Count of all post records, including questions, answers, and other post types."
      - id: total_questions
        expr: "COUNT(CASE WHEN PostTypeId = 1 THEN Id END)"
        synonyms: [question count, questions asked]
        desc: "Count of posts whose PostTypeId indicates a question."
      - id: total_answers
        expr: "COUNT(CASE WHEN PostTypeId = 2 THEN Id END)"
        synonyms: [answer count, answers submitted]
        desc: "Count of posts whose PostTypeId indicates an answer."
      - id: total_favorites
        expr: "SUM(FavoriteCount)"
        synonyms: [favorites, bookmarks, favorite count]
        desc: "Sum of favorite marks across all posts."
      - id: total_comments
        expr: "SUM(CommentCount)"
        synonyms: [comment count, discussion volume]
        desc: "Sum of comments attached to all posts."
      - id: total_answer_count
        expr: "SUM(AnswerCount)"
        synonyms: [sum of answers, answers received]
        desc: "Sum of the AnswerCount field across posts, representing total answers linked to questions."
      - id: total_views
        expr: "SUM(ViewCount)"
        synonyms: [views, page views, total view count]
        desc: "Sum of view counts across all posts."
      - id: total_score
        expr: "SUM(Score)"
        synonyms: [net votes, vote total, community score]
        desc: "Sum of net community vote scores across all posts."
      - id: average_score
        expr: "AVG(CAST(Score AS REAL))"
        synonyms: [mean score, avg votes, average vote score]
        desc: "Average net community vote score per post."
      - id: average_views_per_post
        expr: "AVG(CAST(ViewCount AS REAL))"
        synonyms: [avg views, mean views, views per post]
        desc: "Average number of views per post."
      - id: average_answers_per_question
        expr: "CAST(SUM(CASE WHEN PostTypeId = 1 THEN AnswerCount ELSE 0 END) AS REAL) / NULLIF(COUNT(CASE WHEN PostTypeId = 1 THEN Id END), 0)"
        synonyms: [answers per question, response depth, avg answers]
        desc: "Average number of answers received per question."
      - id: accepted_answer_count
        expr: "COUNT(CASE WHEN PostTypeId = 1 AND NOT AcceptedAnswerId IS NULL THEN Id END)"
        synonyms: [accepted answers, solved questions]
        desc: "Count of questions that have an accepted answer."
      - id: answer_acceptance_rate
        expr: "CAST(COUNT(CASE WHEN PostTypeId = 1 AND NOT AcceptedAnswerId IS NULL THEN Id END) AS REAL) / NULLIF(COUNT(CASE WHEN PostTypeId = 1 THEN Id END), 0)"
        synonyms: [acceptance rate, percent solved, resolution rate]
        desc: "Share of questions that have an accepted answer."
      - id: unanswered_question_count
        expr: "COUNT(CASE WHEN PostTypeId = 1 AND COALESCE(AnswerCount, 0) = 0 THEN Id END)"
        synonyms: [unanswered questions, questions without answers, open questions]
        desc: "Count of questions with zero answers."
      - id: unanswered_question_rate
        expr: "CAST(COUNT(CASE WHEN PostTypeId = 1 AND COALESCE(AnswerCount, 0) = 0 THEN Id END) AS REAL) / NULLIF(COUNT(CASE WHEN PostTypeId = 1 THEN Id END), 0)"
        synonyms: [unanswered rate, no-answer rate]
        desc: "Share of questions that have zero answers."
      - id: closed_post_count
        expr: "COUNT(CASE WHEN NOT ClosedDate IS NULL THEN Id END)"
        synonyms: [closed posts, locked posts]
        desc: "Count of posts that have been closed to new answers or edits."
      - id: community_owned_post_count
        expr: "COUNT(CASE WHEN NOT CommunityOwnedDate IS NULL THEN Id END)"
        synonyms: [community wiki posts, community owned posts]
        desc: "Count of posts converted to community ownership."
      - id: average_engagement_per_post
        expr: "AVG(CAST(COALESCE(FavoriteCount, 0) + COALESCE(CommentCount, 0) + COALESCE(AnswerCount, 0) AS REAL))"
        synonyms: [engagement rate, avg interactions, community engagement per post]
        desc: "Average of favorites, comments, and answers combined per post."
      - id: distinct_owners
        expr: "COUNT(DISTINCT OwnerUserId)"
        synonyms: [active authors, unique contributors, distinct contributors]
        desc: "Count of distinct users who own or created at least one post."
      - id: distinct_editors
        expr: "COUNT(DISTINCT LastEditorUserId)"
        synonyms: [active editors, unique editors]
        desc: "Count of distinct users who most recently edited at least one post."
    dimensions:
      - id: PostTypeId
        type: physical
        column: "PostTypeId"
        column_in_sql: "PostTypeId"
        synonyms: [post type code, post category, content type]
        role: MeasureCandidate
      - id: post_type
        type: derived
        logic: "CASE WHEN PostTypeId = 1 THEN 'Question' WHEN PostTypeId = 2 THEN 'Answer' WHEN PostTypeId = 3 THEN 'Orphaned Tag Wiki' WHEN PostTypeId = 4 THEN 'Tag Wiki Excerpt' WHEN PostTypeId = 5 THEN 'Tag Wiki' ELSE 'Other' END"
        synonyms: [content type, post category, post kind]
        role: SliceKey
      - id: post_type_id
        type: derived
        logic: "PostTypeId"
        synonyms: [type code, post type id]
        role: MeasureCandidate
      - id: creation_year
        type: derived
        logic: "YEAR(DATE(CAST(CreaionDate AS TIMESTAMP)))"
        synonyms: [year created, post year, publication year]
        role: MeasureCandidate
      - id: creation_month
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(CAST(CreaionDate AS TIMESTAMP))), MONTH(DATE(CAST(CreaionDate AS TIMESTAMP))), 1)"
        synonyms: [month created, monthly period, post month]
        role: TimeIndex
      - id: creation_date
        type: derived
        logic: "CAST(CreaionDate AS TIMESTAMP)"
        synonyms: [created on, post date, publication date]
        role: TimeIndex
      - id: last_activity_date
        type: derived
        logic: "CAST(LasActivityDate AS TIMESTAMP)"
        synonyms: [last active, latest activity]
        role: TimeIndex
      - id: is_closed
        type: derived
        logic: "CASE WHEN NOT ClosedDate IS NULL THEN 'Closed' ELSE 'Open' END"
        synonyms: [closed status, open or closed]
        role: SliceKey
      - id: is_community_owned
        type: derived
        logic: "CASE WHEN NOT CommunityOwnedDate IS NULL THEN 'Community Owned' ELSE 'User Owned' END"
        synonyms: [community wiki flag, ownership type]
        role: SliceKey
      - id: answer_status
        type: derived
        logic: "CASE WHEN PostTypeId <> 1 THEN 'Not Applicable' WHEN NOT AcceptedAnswerId IS NULL THEN 'Accepted Answer' WHEN COALESCE(AnswerCount, 0) > 0 THEN 'Answered Without Accepted' ELSE 'Unanswered' END"
        synonyms: [resolution status, question status, answered status]
        role: SliceKey
      - id: score_band
        type: derived
        logic: "CASE WHEN Score IS NULL THEN 'Unknown' WHEN Score < 0 THEN 'Negative' WHEN Score = 0 THEN 'Zero' WHEN Score BETWEEN 1 AND 4 THEN '1 to 4' WHEN Score BETWEEN 5 AND 19 THEN '5 to 19' ELSE '20 or More' END"
        synonyms: [vote band, popularity band, rating tier]
        role: SliceKey
      - id: view_band
        type: derived
        logic: "CASE WHEN ViewCount IS NULL THEN 'Unknown' WHEN ViewCount < 100 THEN 'Under 100' WHEN ViewCount BETWEEN 100 AND 999 THEN '100 to 999' WHEN ViewCount BETWEEN 1000 AND 9999 THEN '1,000 to 9,999' ELSE '10,000 or More' END"
        synonyms: [traffic band, view tier, popularity tier]
        role: SliceKey
      - id: primary_tag
        type: derived
        logic: "CASE WHEN Tags IS NULL THEN 'Untagged' ELSE SUBSTRING(Tags, 2, INSTR(Tags, '>') - 2) END"
        synonyms: [main topic, primary topic, first tag]
        role: SliceKey
      - id: tags
        type: derived
        logic: "COALESCE(Tags, 'Untagged')"
        synonyms: [topics, labels, keywords]
        role: SliceKey
      - id: owner_display_name
        type: derived
        logic: "COALESCE(OwnerDisplayName, 'Unknown')"
        synonyms: [author name, poster, contributor name]
        role: SliceKey
      - id: last_editor_display_name
        type: derived
        logic: "COALESCE(LastEditorDisplayName, 'Unknown')"
        synonyms: [editor name, last modified by]
        role: SliceKey
      - id: has_been_edited
        type: derived
        logic: "CASE WHEN NOT LastEditDate IS NULL THEN 'Edited' ELSE 'Never Edited' END"
        synonyms: [edit status, modified flag]
        role: SliceKey
      - id: is_answer
        type: derived
        logic: "CASE WHEN NOT ParentId IS NULL THEN 'Answer' ELSE 'Top-Level Post' END"
        synonyms: [answer flag, reply indicator, linked to question]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - AcceptedAnswerId (bigint): The identifier of the answer that the question owner has marked as accepted.
      - AnswerCount (bigint): The number of answers submitted in response to the post.
      - Body (nvarchar): The full text content of the post, including the question, answer, or other message.
      - ClosedDate (nvarchar): The date and time when the post was closed to new answers or edits.
      - CommentCount (bigint): The number of comments attached to the post.
      - CommunityOwnedDate (nvarchar): The date and time when the post was converted to community-owned, meaning no single user owns it.
      - CreaionDate (nvarchar): The date and time when the post was originally created.
      - FavoriteCount (bigint): The number of times users have marked the post as a favorite.
      - Id (bigint): The unique system identifier for each post record.
      - LasActivityDate (nvarchar): The date and time of the most recent activity on the post, including edits, answers, comments, or votes.
      - LastEditDate (nvarchar): The date and time when the post was most recently edited.
      - LastEditorDisplayName (nvarchar): The display name of the user who most recently edited the post.
      - LastEditorUserId (bigint): The unique identifier of the user who most recently edited the post.
      - OwnerDisplayName (nvarchar): The display name of the user who created or owns the post.
      - OwnerUserId (bigint): The unique identifier of the user who created or owns the post.
      - ParentId (bigint): The identifier of the parent post that this post is linked to, such as the question for an answer.
      - PostTypeId (bigint): The code indicating the type of post, such as question, answer, or wiki.
        values: '2' (47,755) = Answer contributed to a question; '1' (42,912) = Question posted by a community member; '5' (640) = Tag wiki, the full description for a tag; '4' (639) = Tag wiki excerpt, a short tag description; '6' (9) = Moderator nomination post; '3' (6) = Orphaned tag wiki no longer attached to a tag; '7' (5) = Wiki placeholder for a not-yet-written wiki
      - Score (bigint): The net community vote score for the post, calculated as upvotes minus downvotes.
      - Tags (nvarchar): The set of topic labels associated with the post, typically stored as a delimited string.
      - Title (nvarchar): The headline or subject text summarizing the post's content.
      - ViewCount (bigint): The total number of times the post has been viewed.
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
        synonyms: [total tag count, total tag applications, overall tag usage, tag usage volume]
        desc: "Sum of the number of times all tags have been applied across posts."
      - id: average_usage_per_tag
        expr: "CAST(SUM(\"Count\") AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT \"Id\"), 0)"
        synonyms: [avg tag usage, mean tag popularity, average tag frequency]
        desc: "Average number of post applications per tag, calculated as total usage divided by the count of tag records."
      - id: max_tag_usage
        expr: "MAX(\"Count\")"
        synonyms: [peak tag usage, most used tag count, top tag usage]
        desc: "Highest usage count recorded for any single tag, indicating the most popular topic."
      - id: min_tag_usage
        expr: "MIN(\"Count\")"
        synonyms: [lowest tag usage, least used tag count]
        desc: "Lowest usage count recorded for any tag, useful for spotting rarely used topics."
      - id: distinct_tag_count
        expr: "COUNT(DISTINCT \"Id\")"
        synonyms: [number of tags, tag count, total tags, topic count]
        desc: "Number of unique tag records in the table."
      - id: distinct_tag_name_count
        expr: "COUNT(DISTINCT \"TagName\")"
        synonyms: [unique tag names, distinct topic labels]
        desc: "Number of unique tag text labels, which checks for duplicate names across records."
      - id: tags_with_wiki_post
        expr: "COUNT(DISTINCT CASE WHEN NOT \"WikiPostId\" IS NULL THEN \"Id\" END)"
        synonyms: [wiki-linked tags, tags with wiki entries]
        desc: "Number of tags linked to a wiki post."
      - id: tags_with_excerpt_post
        expr: "COUNT(DISTINCT CASE WHEN NOT \"ExcerptPostId\" IS NULL THEN \"Id\" END)"
        synonyms: [excerpt-linked tags, tags with summaries]
        desc: "Number of tags linked to an excerpt post that serves as the wiki summary."
      - id: wiki_coverage_rate
        expr: "CAST(COUNT(DISTINCT CASE WHEN NOT \"WikiPostId\" IS NULL THEN \"Id\" END) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT \"Id\"), 0)"
        synonyms: [wiki documentation rate, percent of tags with wiki, wiki tag coverage]
        desc: "Share of tags that have an associated wiki post, expressed as a ratio between 0 and 1."
      - id: usage_share_of_top_tags
        expr: "CAST(SUM(CASE WHEN \"Count\" >= 1000 THEN \"Count\" ELSE 0 END) AS REAL(18, 4)) / NULLIF(SUM(\"Count\"), 0)"
        synonyms: [top tag concentration, popular tag usage share, head tag share]
        desc: "Share of total tag usage held by tags with usage at or above 1000 applications, expressed as a ratio between 0 and 1."
    dimensions:
      - id: TagName
        type: physical
        column: "TagName"
        column_in_sql: "TagName"
        synonyms: [tag label, tag text, category name]
        role: SliceKey
      - id: tag_name
        type: derived
        logic: "\"TagName\""
        synonyms: [topic, tag label, category name, subject]
        role: SliceKey
      - id: tag_id
        type: derived
        logic: "\"Id\""
        synonyms: [tag key, tag identifier]
        role: MeasureCandidate
      - id: tag_name_first_letter
        type: derived
        logic: "UPPER(LEFT(CAST(\"TagName\" AS TEXT), 1))"
        synonyms: [tag initial, alphabetical group]
        role: SliceKey
      - id: tag_name_length_group
        type: derived
        logic: "CASE WHEN \"TagName\" IS NULL THEN 'Unknown' WHEN LENGTH(CAST(\"TagName\" AS TEXT)) <= 5 THEN 'Short' WHEN LENGTH(CAST(\"TagName\" AS TEXT)) <= 15 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length band, tag length category]
        role: SliceKey
      - id: usage_tier
        type: derived
        logic: "CASE WHEN \"Count\" IS NULL THEN 'Unknown' WHEN \"Count\" >= 1000 THEN 'Very High' WHEN \"Count\" >= 100 THEN 'High' WHEN \"Count\" >= 10 THEN 'Medium' ELSE 'Low' END"
        synonyms: [popularity tier, tag popularity band, usage band]
        role: SliceKey
      - id: wiki_tag_flag
        type: derived
        logic: "CASE WHEN NOT \"WikiPostId\" IS NULL THEN 'Has Wiki' ELSE 'No Wiki' END"
        synonyms: [wiki status, documented tag flag]
        role: SliceKey
      - id: excerpt_tag_flag
        type: derived
        logic: "CASE WHEN NOT \"ExcerptPostId\" IS NULL THEN 'Has Excerpt' ELSE 'No Excerpt' END"
        synonyms: [summary status, excerpt status]
        role: SliceKey
      - id: tag_documentation_status
        type: derived
        logic: "CASE WHEN NOT \"WikiPostId\" IS NULL AND NOT \"ExcerptPostId\" IS NULL THEN 'Fully Documented' WHEN NOT \"WikiPostId\" IS NULL OR NOT \"ExcerptPostId\" IS NULL THEN 'Partially Documented' ELSE 'Undocumented' END"
        synonyms: [documentation level, wiki completeness, tag doc status]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Count (bigint): The number of times a tag has been used across posts.
      - ExcerptPostId (bigint): The unique identifier of the post that serves as the excerpt or summary for a wiki entry.
      - Id (bigint): The unique system-generated identifier for the tag record.
      - TagName (nvarchar): The text label of the tag used to categorize or classify content.
      - WikiPostId (bigint): The unique identifier of the wiki post that a tag is associated with.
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
      - id: total_users
        expr: "COUNT(Id)"
        synonyms: [total members, member count, registered users, community size]
        desc: "Count of registered user records in the community."
      - id: distinct_network_accounts
        expr: "COUNT(DISTINCT AccountId)"
        synonyms: [unique accounts, linked accounts, cross-site accounts]
        desc: "Count of unique network account IDs linked to users across sites."
      - id: total_reputation
        expr: "SUM(Reputation)"
        synonyms: [reputation points, sum of reputation, total reputation score]
        desc: "Sum of reputation scores earned by all users."
      - id: average_reputation
        expr: "AVG(CAST(Reputation AS REAL))"
        synonyms: [mean reputation, avg reputation score, typical reputation]
        desc: "Mean reputation score per user."
      - id: max_reputation
        expr: "MAX(Reputation)"
        synonyms: [top reputation, highest reputation score]
        desc: "Highest reputation score held by any user."
      - id: total_upvotes
        expr: "SUM(UpVotes)"
        synonyms: [upvotes cast, total up votes, positive votes]
        desc: "Sum of upvotes cast by users on posts."
      - id: total_downvotes
        expr: "SUM(DownVotes)"
        synonyms: [downvotes cast, total down votes, negative votes]
        desc: "Sum of downvotes cast by users on posts."
      - id: net_votes
        expr: "SUM(UpVotes) - SUM(DownVotes)"
        synonyms: [net vote balance, votes net, upvote minus downvote]
        desc: "Total upvotes minus total downvotes cast by users."
      - id: upvote_downvote_ratio
        expr: "CAST(SUM(UpVotes) AS REAL) / NULLIF(SUM(DownVotes), 0)"
        synonyms: [up/down ratio, vote ratio, positivity ratio]
        desc: "Ratio of total upvotes to total downvotes cast; null when no downvotes exist."
      - id: total_profile_views
        expr: "SUM(Views)"
        synonyms: [profile views, total views, profile impressions]
        desc: "Sum of times user profiles have been viewed."
      - id: average_profile_views
        expr: "AVG(CAST(Views AS REAL))"
        synonyms: [avg profile views, views per user, mean profile views]
        desc: "Mean number of profile views per user."
      - id: average_age
        expr: "AVG(CAST(Age AS REAL))"
        synonyms: [mean age, avg user age, typical member age]
        desc: "Mean self-reported age across users who provided an age; aggregated only."
      - id: users_with_location
        expr: "COUNT(CASE WHEN LTRIM(RTRIM(Location)) <> '' THEN Id END)"
        synonyms: [located users, users with geography, profiles with location]
        desc: "Count of users who entered a non-blank location in their profile."
      - id: users_with_website
        expr: "COUNT(CASE WHEN LTRIM(RTRIM(WebsiteUrl)) <> '' THEN Id END)"
        synonyms: [users with homepage, profiles with website, website listed count]
        desc: "Count of users who listed a non-blank website URL."
      - id: users_with_profile_image
        expr: "COUNT(CASE WHEN LTRIM(RTRIM(ProfileImageUrl)) <> '' THEN Id END)"
        synonyms: [users with avatar, profile picture count, users with photo]
        desc: "Count of users who have a non-blank profile image URL."
      - id: profile_completion_rate
        expr: "CAST(COUNT(CASE WHEN LTRIM(RTRIM(AboutMe)) <> '' AND LTRIM(RTRIM(Location)) <> '' AND LTRIM(RTRIM(ProfileImageUrl)) <> '' THEN Id END) AS REAL) / NULLIF(COUNT(Id), 0)"
        synonyms: [profile completeness, complete profile share, profile fill rate]
        desc: "Share of users with a non-blank AboutMe, Location, and ProfileImageUrl."
    dimensions:
      - id: Location
        type: physical
        column: "Location"
        column_in_sql: "Location"
        synonyms: [user location, city, geographic area]
        role: SliceKey
      - id: user_location
        type: derived
        logic: "CASE WHEN LTRIM(RTRIM(Location)) = '' OR Location IS NULL THEN 'Unknown' ELSE LTRIM(RTRIM(Location)) END"
        synonyms: [location, geography, city, country, region]
        role: SliceKey
      - id: age_group
        type: derived
        logic: "CASE WHEN Age IS NULL THEN 'Not Provided' WHEN Age < 18 THEN 'Under 18' WHEN Age BETWEEN 18 AND 24 THEN '18-24' WHEN Age BETWEEN 25 AND 34 THEN '25-34' WHEN Age BETWEEN 35 AND 44 THEN '35-44' WHEN Age BETWEEN 45 AND 54 THEN '45-54' WHEN Age BETWEEN 55 AND 64 THEN '55-64' ELSE '65+' END"
        synonyms: [age band, age bracket, demographic age group]
        role: SliceKey
      - id: creation_date
        type: derived
        logic: "DATE(DATETIME(CreationDate))"
        synonyms: [sign-up date, join date, registration date, member since]
        role: TimeIndex
      - id: creation_year
        type: derived
        logic: "YEAR(DATE(DATETIME(CreationDate)))"
        synonyms: [sign-up year, join year, cohort year, registration year]
        role: MeasureCandidate
      - id: creation_month
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(DATETIME(CreationDate))), MONTH(DATE(DATETIME(CreationDate))), 1)"
        synonyms: [sign-up month, join month, monthly cohort, registration month]
        role: TimeIndex
      - id: tenure_band
        type: derived
        logic: "CASE WHEN DATETIME(CreationDate) IS NULL THEN 'Unknown' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATETIME(CreationDate))) AS INTEGER) < 365 THEN 'Under 1 Year' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATETIME(CreationDate))) AS INTEGER) < 1095 THEN '1-3 Years' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATETIME(CreationDate))) AS INTEGER) < 1825 THEN '3-5 Years' ELSE '5+ Years' END"
        synonyms: [tenure group, membership length, account age band, member tenure]
        role: SliceKey
      - id: last_access_date
        type: derived
        logic: "DATETIME(LastAccessDate)"
        synonyms: [last login, last seen, last active date, last visit]
        role: TimeIndex
      - id: activity_status
        type: derived
        logic: "CASE WHEN DATETIME(LastAccessDate) IS NULL THEN 'Unknown' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATETIME(LastAccessDate))) AS INTEGER) <= 30 THEN 'Active' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATETIME(LastAccessDate))) AS INTEGER) <= 180 THEN 'Lapsed' ELSE 'Dormant' END"
        synonyms: [user activity level, engagement status, recency status, active user flag]
        role: SliceKey
      - id: days_since_last_access
        type: derived
        logic: "CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATETIME(LastAccessDate))) AS INTEGER)"
        synonyms: [recency days, days inactive, time since last visit]
        role: MeasureCandidate
      - id: reputation_band
        type: derived
        logic: "CASE WHEN Reputation IS NULL THEN 'Unknown' WHEN Reputation < 100 THEN 'Low (0-99)' WHEN Reputation < 1000 THEN 'Medium (100-999)' WHEN Reputation < 10000 THEN 'High (1,000-9,999)' ELSE 'Top (10,000+)' END"
        synonyms: [reputation tier, reputation level, reputation group, user rank tier]
        role: SliceKey
      - id: voting_behavior
        type: derived
        logic: "CASE WHEN COALESCE(UpVotes, 0) + COALESCE(DownVotes, 0) = 0 THEN 'No Votes' WHEN COALESCE(UpVotes, 0) > 2 * COALESCE(DownVotes, 0) THEN 'Upvote-Leaning' WHEN COALESCE(DownVotes, 0) > 2 * COALESCE(UpVotes, 0) THEN 'Downvote-Leaning' ELSE 'Balanced' END"
        synonyms: [voting pattern, voter type, vote behavior segment]
        role: SliceKey
      - id: profile_views_band
        type: derived
        logic: "CASE WHEN Views IS NULL THEN 'Unknown' WHEN Views = 0 THEN 'No Views' WHEN Views < 10 THEN '1-9' WHEN Views < 100 THEN '10-99' WHEN Views < 1000 THEN '100-999' ELSE '1,000+' END"
        synonyms: [profile popularity, view count band, profile visibility tier]
        role: SliceKey
      - id: has_website
        type: derived
        logic: "CASE WHEN LTRIM(RTRIM(WebsiteUrl)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [website provided, has homepage, website flag]
        role: SliceKey
      - id: has_profile_image
        type: derived
        logic: "CASE WHEN LTRIM(RTRIM(ProfileImageUrl)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [has avatar, photo provided, profile picture flag]
        role: SliceKey
      - id: has_about_me
        type: derived
        logic: "CASE WHEN LTRIM(RTRIM(AboutMe)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [bio provided, has biography, self-description flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - AboutMe (nvarchar): The free-text biography or self-description provided by the user in their profile.
      - AccountId (bigint): The unique identifier linking the user to their underlying network account across sites.
      - Age (bigint) [unit: years]: The age of the user in years, as self-reported in their profile.
      - CreationDate (nvarchar): The date and time the user account was created, stored as text.
      - DisplayName (nvarchar): The name the user has chosen to show publicly on the platform.
      - DownVotes (bigint): The total number of downvotes the user has cast on posts.
      - Id (bigint): The unique system-generated identifier for each user record.
      - LastAccessDate (nvarchar): The date and time the user last accessed the platform, stored as text.
      - Location (nvarchar): The geographic location the user has entered in their profile, such as a city or country.
      - ProfileImageUrl (nvarchar): The web address of the user's profile picture.
      - Reputation (bigint): The numeric reputation score the user has earned through platform contributions.
      - UpVotes (bigint): The total number of upvotes the user has cast on posts.
      - Views (bigint): The number of times the user's profile has been viewed.
      - WebsiteUrl (nvarchar): The web address of the user's personal or professional website, as listed in their profile.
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
        synonyms: [vote volume, number of votes, total vote count, vote count]
        desc: "Count of all vote records cast on posts."
      - id: distinct_voters
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique voters, active voters, voting users, unique users voting]
        desc: "Count of unique users who cast at least one vote."
      - id: distinct_posts_voted
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with votes, voted posts, unique posts engaged, engaged posts]
        desc: "Count of unique posts that received at least one vote."
      - id: avg_votes_per_voter
        expr: "CAST(COUNT(Id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [votes per user, voting intensity, average votes per member]
        desc: "Average number of votes cast per distinct voting user."
      - id: avg_votes_per_post
        expr: "CAST(COUNT(Id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [votes per post, average post engagement, post vote density]
        desc: "Average number of votes received per post that has been voted on."
      - id: upvote_count
        expr: "SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END)"
        synonyms: [upvotes, positive votes, up votes, likes]
        desc: "Count of upvote votes (VoteTypeId = 2)."
      - id: downvote_count
        expr: "SUM(CASE WHEN VoteTypeId = 3 THEN 1 ELSE 0 END)"
        synonyms: [downvotes, negative votes, down votes, dislikes]
        desc: "Count of downvote votes (VoteTypeId = 3)."
      - id: net_votes
        expr: "SUM(CASE WHEN VoteTypeId = 2 THEN 1 WHEN VoteTypeId = 3 THEN -1 ELSE 0 END)"
        synonyms: [net score, approval balance, upvotes minus downvotes, net sentiment]
        desc: "Upvotes minus downvotes, a measure of net community approval."
      - id: upvote_ratio
        expr: "CAST(SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(SUM(CASE WHEN VoteTypeId IN (2, 3) THEN 1 ELSE 0 END), 0)"
        synonyms: [positive feedback rate, approval rate, upvote share, positive sentiment ratio]
        desc: "Share of up and down votes that are upvotes, from 0 to 1."
      - id: accepted_answer_count
        expr: "SUM(CASE WHEN VoteTypeId = 1 THEN 1 ELSE 0 END)"
        synonyms: [accepted answers, acceptances, accepted votes]
        desc: "Count of votes marking an answer as accepted by the original poster (VoteTypeId = 1)."
      - id: total_bounty_amount
        expr: "SUM(BountyAmount)"
        synonyms: [total bounty, bounty points, reputation offered, bounty value]
        desc: "Sum of reputation points offered as bounties across votes."
      - id: avg_bounty_amount
        expr: "AVG(CAST(BountyAmount AS REAL(18, 2)))"
        synonyms: [average bounty, mean bounty, typical bounty size]
        desc: "Average reputation bounty per vote record that carries a bounty amount."
      - id: bounty_vote_count
        expr: "SUM(CASE WHEN BountyAmount > 0 THEN 1 ELSE 0 END)"
        synonyms: [bounties offered, bounty count, bountied votes]
        desc: "Count of vote records that have a bounty amount greater than zero."
      - id: bounty_share_of_votes
        expr: "CAST(SUM(CASE WHEN BountyAmount > 0 THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(Id), 0)"
        synonyms: [bounty rate, percent with bounty, bounty penetration]
        desc: "Proportion of vote records that carry a bounty amount greater than zero."
    dimensions:
      - id: VoteTypeId
        type: physical
        column: "VoteTypeId"
        column_in_sql: "VoteTypeId"
        synonyms: [vote type code, vote category, vote kind]
        role: MeasureCandidate
      - id: vote_type_id
        type: derived
        logic: "VoteTypeId"
        synonyms: [vote code, vote type code, vote category ID]
        role: MeasureCandidate
      - id: vote_type_name
        type: derived
        logic: "CASE VoteTypeId WHEN 1 THEN 'Accepted By Originator' WHEN 2 THEN 'Upvote' WHEN 3 THEN 'Downvote' WHEN 4 THEN 'Offensive' WHEN 5 THEN 'Favorite' WHEN 6 THEN 'Close' WHEN 7 THEN 'Reopen' WHEN 8 THEN 'Bounty Start' WHEN 9 THEN 'Bounty Close' WHEN 10 THEN 'Deletion' WHEN 11 THEN 'Undeletion' WHEN 12 THEN 'Spam' WHEN 15 THEN 'Moderator Review' WHEN 16 THEN 'Approve Edit Suggestion' ELSE 'Other' END"
        synonyms: [vote type, vote category, vote kind, vote label]
        role: SliceKey
      - id: vote_sentiment
        type: derived
        logic: "CASE WHEN VoteTypeId IN (1, 2) THEN 'Positive' WHEN VoteTypeId IN (3, 4, 12) THEN 'Negative' ELSE 'Neutral' END"
        synonyms: [feedback sentiment, vote polarity, positive negative group, approval category]
        role: SliceKey
      - id: has_bounty
        type: derived
        logic: "CASE WHEN BountyAmount > 0 THEN 'Yes' ELSE 'No' END"
        synonyms: [bounty flag, bountied, bounty indicator]
        role: SliceKey
      - id: bounty_band
        type: derived
        logic: "CASE WHEN BountyAmount IS NULL OR BountyAmount = 0 THEN 'None' WHEN BountyAmount < 100 THEN 'Small (1-99)' WHEN BountyAmount < 200 THEN 'Medium (100-199)' ELSE 'Large (200+)' END"
        synonyms: [bounty tier, bounty size group, bounty range]
        role: SliceKey
      - id: vote_date
        type: derived
        logic: "DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))"
        synonyms: [voting date, date of vote, vote day]
        role: TimeIndex
      - id: vote_year
        type: derived
        logic: "YEAR(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f')))"
        synonyms: [year, vote calendar year, annual]
        role: MeasureCandidate
      - id: vote_month
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))), MONTH(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))), 1)"
        synonyms: [month, monthly period, vote month start]
        role: TimeIndex
      - id: vote_day_of_week
        type: derived
        logic: "STRFTIME('%A', CAST(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f') AS TIMESTAMP))"
        synonyms: [weekday, day of week, voting weekday]
        role: SliceKey
      - id: vote_hour_of_day
        type: derived
        logic: "EXTRACT(HOUR FROM STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))"
        synonyms: [hour, time of day, voting hour]
        role: MeasureCandidate
      - id: voter_user_id
        type: derived
        logic: "UserId"
        synonyms: [user ID, member ID, voter ID, account ID]
        role: MeasureCandidate
      - id: post_id
        type: derived
        logic: "PostId"
        synonyms: [question ID, answer ID, content ID, post identifier]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - BountyAmount (bigint): The reputation points offered as a bounty on a post, awarded to the answer that earns the bounty.
        values: '50' (53) = Bounty of 50 reputation points offered; '100' (30) = Bounty of 100 reputation points offered; '25' (12) = Bounty of 25 reputation points offered; '150' (3) = Bounty of 150 reputation points offered; '0' (2) = No reputation bounty offered; '200' (1) = Bounty of 200 reputation points offered
      - CreationDate (nvarchar): The date and time when the record was created, stored as a text string.
      - Id (bigint): The unique primary key identifying each individual record in the table.
      - PostId (bigint): The unique identifier of the post (question or answer) associated with the record.
      - UserId (bigint): The unique identifier of the user associated with the record.
      - VoteTypeId (bigint): The code identifying the category of vote cast, such as upvote, downvote, or accepted answer.
        values: '2' (33,323) = Upvote on a post; '5' (3,365) = Favorite marking on a post; '1' (1,451) = Accepted answer by original asker; '3' (444) = Downvote on a post; '16' (111); '15' (72); '8' (60) = Bounty started on a post; '9' (59) = Bounty closed and awarded; '11' (44) = Post undeletion vote; '10' (1) = Post deletion vote
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON votes.UserId = users.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON votes.PostId = posts.Id"
        cardinality: many_to_one
