semantic_models:
  - table_name: badges
    name: "Community Member Badge Awards"
    type: Physical Table
    measures:
      - id: total_badges_awarded
        expr: "COUNT(Id)"
        synonyms: [badge count, total awards, number of badges, total achievements awarded]
        desc: "Count of all badge award records."
      - id: distinct_badge_recipients
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique badge earners, distinct recipients, users with badges, unique achievers]
        desc: "Count of unique users who have received at least one badge."
      - id: distinct_badge_types
        expr: "COUNT(DISTINCT Name)"
        synonyms: [unique badges, number of badge types, distinct achievements]
        desc: "Count of unique badge names awarded."
      - id: avg_badges_per_recipient
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [badges per user, average achievements per user, badge depth per user]
        desc: "Average number of badge awards per user who has received at ..."
      - id: badges_awarded_last_30_days
        expr: "SUM(CASE WHEN DATE(Date) >= DATE(DATE(CURRENT_TIMESTAMP), '-30 DAY') THEN 1 ELSE 0 END)"
        synonyms: [recent badges, 30 day badge awards, recent recognition volume]
        desc: "Count of badge awards dated within the 30 days before the cu..."
      - id: first_badge_award_date
        expr: "MIN(DATE(Date))"
        synonyms: [earliest award date, first award date, program start date]
        desc: "Earliest date on which a badge was awarded."
      - id: last_badge_award_date
        expr: "MAX(DATE(Date))"
        synonyms: [latest award date, most recent badge date, last award date]
        desc: "Most recent date on which a badge was awarded."
    dimensions:
      - id: award_date
        type: derived
        logic: "DATE(Date)"
        synonyms: [badge date, recognition date, achievement date, date awarded]
        role: TimeIndex
      - id: award_year
        type: derived
        logic: "YEAR(DATE(Date))"
        synonyms: [year awarded, badge year]
        role: MeasureCandidate
      - id: award_month
        type: derived
        logic: "STRFTIME('%Y-%m', DATE(Date))"
        synonyms: [award year month, monthly award period, badge month]
        role: SliceKey
      - id: award_day_of_week
        type: derived
        logic: "STRFTIME('%A', CAST(DATE(Date) AS TIMESTAMP))"
        synonyms: [weekday awarded, day name]
        role: SliceKey
      - id: award_recency_bucket
        type: derived
        logic: "CASE WHEN DATE(Date) >= DATE(DATE(CURRENT_TIMESTAMP), '-30 DAY') THEN 'Last 30 Days' WHEN DATE(Date) >= DATE(DATE(CURRENT_TIMESTAMP), '-90 DAY') THEN 'Last 90 Days' WHEN DATE(Date) >= DATE(DATE(CURRENT_TIMESTAMP), '-365 DAY') THEN 'Last 365 Days' ELSE 'Older' END"
        synonyms: [recency group, award age bucket, recent vs historical awards]
        role: SliceKey
      - id: badge_name
        type: derived
        logic: "Name"
        synonyms: [achievement name, badge type, award name, recognition name]
        role: SliceKey
      - id: user_id
        type: derived
        logic: "UserId"
        synonyms: [member id, account id, recipient id, contributor id]
        role: MeasureCandidate
      - id: badge_award_id
        type: derived
        logic: "Id"
        synonyms: [record id, award id, badge record key]
        role: MeasureCandidate
      - id: has_badge_name_flag
        type: derived
        logic: "CASE WHEN NOT Name IS NULL AND LTRIM(RTRIM(Name)) <> '' THEN 'Named' ELSE 'Unnamed' END"
        synonyms: [name completeness, named badge status, data quality flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - Date (nvarchar)
      - Id (bigint)
      - Name (nvarchar)
      - UserId (bigint)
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
        synonyms: [rating, vote total, points]
        desc: "The net community rating or vote total received by the recor..."
      - id: comment_count
        expr: "COUNT(*)"
        synonyms: [total comments, comment volume, number of comments]
        desc: "Total number of comment records in the selected scope."
      - id: active_commenter_count
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [distinct commenters, unique commenters, active users, commenting users]
        desc: "Number of distinct user accounts that created at least one c..."
      - id: posts_with_comments
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [discussed posts, distinct posts commented on, posts with discussion]
        desc: "Number of distinct posts that received at least one comment."
      - id: comments_per_post
        expr: "CAST(COUNT(*) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [average comments per post, comment density, discussion depth]
        desc: "Average number of comments per post that has at least one co..."
      - id: comments_per_commenter
        expr: "CAST(COUNT(*) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [average comments per user, comment frequency, comments per active user]
        desc: "Average number of comments created per distinct commenting u..."
      - id: total_score
        expr: "SUM(CAST(Score AS INTEGER))"
        synonyms: [total votes, net score total, sum of ratings]
        desc: "Sum of net community scores across all comments."
      - id: average_score
        expr: "AVG(CAST(Score AS REAL(18, 4)))"
        synonyms: [mean score, average rating, average votes per comment]
        desc: "Average net community score per comment."
      - id: max_score
        expr: "MAX(Score)"
        synonyms: [top score, highest votes]
        desc: "Highest net community score received by any comment."
      - id: min_score
        expr: "MIN(Score)"
        synonyms: [lowest score, bottom score, minimum votes]
        desc: "Lowest net community score received by any comment."
      - id: positive_score_comment_count
        expr: "SUM(CASE WHEN Score > 0 THEN 1 ELSE 0 END)"
        synonyms: [well received comments, upvoted comments, positively rated comments]
        desc: "Number of comments with a net score greater than zero."
      - id: negative_score_comment_count
        expr: "SUM(CASE WHEN Score < 0 THEN 1 ELSE 0 END)"
        synonyms: [downvoted comments, poorly received comments, negatively rated comments]
        desc: "Number of comments with a net score less than zero."
      - id: positive_score_rate
        expr: "CAST(SUM(CASE WHEN Score > 0 THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(*), 0)"
        synonyms: [upvote rate, percent positive comments, approval rate]
        desc: "Share of comments with a net score greater than zero."
      - id: average_comment_length
        expr: "AVG(CAST(LENGTH(CAST(Text AS TEXT)) AS REAL(18, 2)))"
        synonyms: [average text length, mean comment length, average characters per comment]
        desc: "Average character length of comment text, excluding trailing..."
      - id: unattributed_comment_count
        expr: "SUM(CASE WHEN UserId IS NULL THEN 1 ELSE 0 END)"
        synonyms: [anonymous comments, comments without user, missing user comments]
        desc: "Number of comments with no associated user account ID."
      - id: empty_text_comment_count
        expr: "SUM(CASE WHEN Text IS NULL OR LENGTH(CAST(Text AS TEXT)) = 0 THEN 1 ELSE 0 END)"
        synonyms: [blank comments, no text comments]
        desc: "Number of comments whose text is null or empty."
    dimensions:
      - id: comment_id
        type: derived
        logic: "Id"
        synonyms: [comment key, record ID, comment identifier]
        role: MeasureCandidate
      - id: post_id
        type: derived
        logic: "PostId"
        synonyms: [post key, thread ID, content ID]
        role: MeasureCandidate
      - id: user_id
        type: derived
        logic: "UserId"
        synonyms: [commenter ID, account ID, member ID]
        role: MeasureCandidate
      - id: user_display_name
        type: derived
        logic: "UserDisplayName"
        synonyms: [commenter name, username, screen name, handle]
        role: SliceKey
      - id: comment_timestamp
        type: derived
        logic: "CAST(CreationDate AS TIMESTAMP)"
        synonyms: [created at, comment datetime, posted at]
        role: Dimension
      - id: comment_date
        type: derived
        logic: "DATE(CAST(CreationDate AS TIMESTAMP))"
        synonyms: [comment day, activity date, posting date]
        role: TimeIndex
      - id: comment_month
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(CAST(CreationDate AS TIMESTAMP))), MONTH(DATE(CAST(CreationDate AS TIMESTAMP))), 1)"
        synonyms: [month, monthly period, month start]
        role: TimeIndex
      - id: comment_year
        type: derived
        logic: "YEAR(DATE(CAST(CreationDate AS TIMESTAMP)))"
        synonyms: [year, annual period]
        role: MeasureCandidate
      - id: comment_day_of_week
        type: derived
        logic: "STRFTIME('%A', CAST(CreationDate AS TIMESTAMP))"
        synonyms: [weekday, day name]
        role: SliceKey
      - id: comment_hour_of_day
        type: derived
        logic: "EXTRACT(HOUR FROM CAST(CreationDate AS TIMESTAMP))"
        synonyms: [hour, time of day bucket, posting hour]
        role: MeasureCandidate
      - id: score_band
        type: derived
        logic: "CASE WHEN Score IS NULL THEN 'Unknown' WHEN Score < 0 THEN 'Negative' WHEN Score = 0 THEN 'Zero' WHEN Score BETWEEN 1 AND 4 THEN 'Low Positive' WHEN Score BETWEEN 5 AND 19 THEN 'Medium Positive' ELSE 'High Positive' END"
        synonyms: [rating band, vote band, score category]
        role: SliceKey
      - id: commenter_type
        type: derived
        logic: "CASE WHEN UserId IS NULL THEN 'Unattributed' ELSE 'Attributed' END"
        synonyms: [user type, account status, anonymous vs registered]
        role: SliceKey
      - id: text_length_band
        type: derived
        logic: "CASE WHEN Text IS NULL OR LENGTH(CAST(Text AS TEXT)) = 0 THEN 'Empty' WHEN LENGTH(CAST(Text AS TEXT)) <= 100 THEN 'Short' WHEN LENGTH(CAST(Text AS TEXT)) <= 500 THEN 'Medium' ELSE 'Long' END"
        synonyms: [comment length category, text size band, verbosity band]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - CreationDate (nvarchar)
      - Id (bigint)
      - PostId (bigint)
      - Score (bigint)
      - Text (nvarchar)
      - UserDisplayName (nvarchar)
      - UserId (bigint)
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
      - id: history_event_count
        expr: "COUNT(Id)"
        synonyms: [total history events, change count, number of edits logged, event volume]
        desc: "Total number of post history events recorded."
      - id: distinct_posts_with_history
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with changes, distinct posts edited, post count with history]
        desc: "Number of distinct posts that have at least one history even..."
      - id: distinct_contributors
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [active editors, unique editors, distinct users, contributor count]
        desc: "Number of distinct users who performed at least one recorded..."
      - id: distinct_revisions
        expr: "COUNT(DISTINCT RevisionGUID)"
        synonyms: [revision count, unique revisions, revision groups]
        desc: "Number of distinct revisions, where each revision groups one..."
      - id: avg_events_per_revision
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT RevisionGUID), 0)"
        synonyms: [changes per revision, avg revision size, events per revision]
        desc: "Average number of individual history events grouped under ea..."
      - id: avg_events_per_post
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [average revisions per post, history depth, events per post]
        desc: "Average number of history events recorded per post that has ..."
      - id: avg_events_per_contributor
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [edits per editor, activity per user, average contributor activity]
        desc: "Average number of history events performed per distinct cont..."
      - id: initial_post_event_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (1, 2, 3) THEN Id END)"
        synonyms: [original post events, creation events, initial revisions]
        desc: "Count of initial title, body, and tag events (type IDs 1, 2,..."
      - id: edit_event_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (4, 5, 6) THEN Id END)"
        synonyms: [edits, user edits, content edits, revision edits]
        desc: "Count of user edit events for title, body, or tags (type IDs..."
      - id: title_edit_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 4 THEN Id END)"
        synonyms: [title changes, title revisions]
        desc: "Count of events where a post title was edited (type ID 4)."
      - id: body_edit_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 5 THEN Id END)"
        synonyms: [body changes, content revisions, text edits]
        desc: "Count of events where a post body was edited (type ID 5)."
      - id: tag_change_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (3, 6, 9) THEN Id END)"
        synonyms: [tag updates, tag edits, retagging events]
        desc: "Count of events where post tags were changed, including init..."
      - id: rollback_event_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (7, 8, 9) THEN Id END)"
        synonyms: [reverts, rollbacks, restored versions]
        desc: "Count of rollback events that restore a previous title, body..."
      - id: rollback_rate
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (7, 8, 9) THEN Id END) * 1.0 / NULLIF(COUNT(Id), 0)"
        synonyms: [revert rate, rollback share, content reversion rate]
        desc: "Share of all history events that are rollbacks, a proxy for ..."
      - id: moderation_event_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId BETWEEN 10 AND 15 THEN Id END)"
        synonyms: [moderation actions, moderator workload, mod actions]
        desc: "Count of moderation actions such as close, reopen, delete, u..."
      - id: moderation_event_rate
        expr: "COUNT(CASE WHEN PostHistoryTypeId BETWEEN 10 AND 15 THEN Id END) * 1.0 / NULLIF(COUNT(Id), 0)"
        synonyms: [moderation share, moderation ratio, mod action rate]
        desc: "Share of all history events that are moderation actions, mea..."
      - id: close_event_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 10 THEN Id END)"
        synonyms: [closures, closed posts, question closures]
        desc: "Count of post closure events (type ID 10)."
      - id: reopen_event_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 11 THEN Id END)"
        synonyms: [reopenings, reopened posts]
        desc: "Count of post reopen events (type ID 11)."
      - id: close_to_reopen_ratio
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 10 THEN Id END) * 1.0 / NULLIF(COUNT(CASE WHEN PostHistoryTypeId = 11 THEN Id END), 0)"
        synonyms: [close reopen balance, closure reversal ratio]
        desc: "Ratio of closure events to reopen events, indicating whether..."
      - id: delete_event_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (12, 13) THEN Id END)"
        synonyms: [deletions, undeletions, removed posts]
        desc: "Count of post deletion and undeletion events (type IDs 12, 1..."
      - id: lock_event_count
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (14, 15) THEN Id END)"
        synonyms: [locks, unlocks, locked posts]
        desc: "Count of post lock and unlock events (type IDs 14, 15)."
      - id: events_with_comment
        expr: "COUNT(CASE WHEN LTRIM(RTRIM(Comment)) <> '' THEN Id END)"
        synonyms: [commented edits, events with reason, annotated changes]
        desc: "Count of history events where the editor entered a non-blank..."
      - id: comment_rate
        expr: "COUNT(CASE WHEN LTRIM(RTRIM(Comment)) <> '' THEN Id END) * 1.0 / NULLIF(COUNT(Id), 0)"
        synonyms: [commentary rate, documented change rate, explanation rate]
        desc: "Share of history events that include a non-blank explanatory..."
      - id: anonymous_event_count
        expr: "COUNT(CASE WHEN UserId IS NULL THEN Id END)"
        synonyms: [unattributed events, system events, null user events]
        desc: "Count of history events with no associated user ID, typicall..."
      - id: avg_text_length
        expr: "AVG(CAST(LENGTH(CAST(Text AS TEXT)) AS REAL(18, 2)))"
        synonyms: [average post length, avg content size, mean body length]
        desc: "Average character length of the post text captured at each h..."
      - id: total_text_characters
        expr: "SUM(CAST(LENGTH(CAST(Text AS TEXT)) AS INTEGER))"
        synonyms: [content volume, total characters stored, text volume]
        desc: "Sum of character lengths of post text across all history eve..."
      - id: events_per_day
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT DATE(CAST(CreationDate AS TIMESTAMP))), 0)"
        synonyms: [daily event rate, daily change volume, average daily edits]
        desc: "Average number of history events per calendar day across the..."
    dimensions:
      - id: PostHistoryTypeId
        type: physical
        column: "PostHistoryTypeId"
        column_in_sql: "PostHistoryTypeId"
        synonyms: [history type code, change type, event type ID]
        role: MeasureCandidate
      - id: event_type_name
        type: derived
        logic: "CASE WHEN PostHistoryTypeId = 1 THEN 'Initial Title' WHEN PostHistoryTypeId = 2 THEN 'Initial Body' WHEN PostHistoryTypeId = 3 THEN 'Initial Tags' WHEN PostHistoryTypeId = 4 THEN 'Edit Title' WHEN PostHistoryTypeId = 5 THEN 'Edit Body' WHEN PostHistoryTypeId = 6 THEN 'Edit Tags' WHEN PostHistoryTypeId = 7 THEN 'Rollback Title' WHEN PostHistoryTypeId = 8 THEN 'Rollback Body' WHEN PostHistoryTypeId = 9 THEN 'Rollback Tags' WHEN PostHistoryTypeId = 10 THEN 'Post Closed' WHEN PostHistoryTypeId = 11 THEN 'Post Reopened' WHEN PostHistoryTypeId = 12 THEN 'Post Deleted' WHEN PostHistoryTypeId = 13 THEN 'Post Undeleted' WHEN PostHistoryTypeId = 14 THEN 'Post Locked' WHEN PostHistoryTypeId = 15 THEN 'Post Unlocked' ELSE 'Other' END"
        synonyms: [change type, history action, event name, edit type label]
        role: SliceKey
      - id: event_category
        type: derived
        logic: "CASE WHEN PostHistoryTypeId IN (1, 2, 3) THEN 'Initial' WHEN PostHistoryTypeId IN (4, 5, 6) THEN 'Edit' WHEN PostHistoryTypeId IN (7, 8, 9) THEN 'Rollback' WHEN PostHistoryTypeId BETWEEN 10 AND 15 THEN 'Moderation' ELSE 'Other' END"
        synonyms: [change group, action family, event bucket]
        role: SliceKey
      - id: content_change_type
        type: derived
        logic: "CASE WHEN PostHistoryTypeId IN (1, 4, 7) THEN 'Title' WHEN PostHistoryTypeId IN (2, 5, 8) THEN 'Body' WHEN PostHistoryTypeId IN (3, 6, 9) THEN 'Tags' WHEN PostHistoryTypeId BETWEEN 10 AND 15 THEN 'Moderation State' ELSE 'Other' END"
        synonyms: [field changed, edited component, change field]
        role: SliceKey
      - id: is_moderation_event
        type: derived
        logic: "CASE WHEN PostHistoryTypeId BETWEEN 10 AND 15 THEN 'Yes' ELSE 'No' END"
        synonyms: [moderation flag, is mod action, moderator action indicator]
        role: SliceKey
      - id: is_rollback_event
        type: derived
        logic: "CASE WHEN PostHistoryTypeId IN (7, 8, 9) THEN 'Yes' ELSE 'No' END"
        synonyms: [revert flag, is revert, rollback indicator]
        role: SliceKey
      - id: event_timestamp
        type: derived
        logic: "CAST(CreationDate AS TIMESTAMP)"
        synonyms: [change timestamp, event datetime, recorded at]
        role: Dimension
      - id: event_date
        type: derived
        logic: "DATE(CAST(CreationDate AS TIMESTAMP))"
        synonyms: [change date, edit date, day of event]
        role: TimeIndex
      - id: event_year
        type: derived
        logic: "YEAR(DATE(CAST(CreationDate AS TIMESTAMP)))"
        synonyms: [year, change year, edit year]
        role: MeasureCandidate
      - id: event_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', CAST(CreationDate AS TIMESTAMP))"
        synonyms: [month, year month, monthly period, reporting month]
        role: SliceKey
      - id: event_quarter
        type: derived
        logic: "CAST(YEAR(DATE(CAST(CreationDate AS TIMESTAMP))) AS TEXT(4)) + '-Q' + CAST(EXTRACT(QUARTER FROM CAST(CreationDate AS TIMESTAMP)) AS TEXT(1))"
        synonyms: [quarter, calendar quarter, fiscal quarter]
        role: SliceKey
      - id: event_day_of_week
        type: derived
        logic: "STRFTIME('%A', CAST(CreationDate AS TIMESTAMP))"
        synonyms: [weekday, day name, day of week]
        role: SliceKey
      - id: event_hour_of_day
        type: derived
        logic: "EXTRACT(HOUR FROM CAST(CreationDate AS TIMESTAMP))"
        synonyms: [hour, time of day, activity hour]
        role: MeasureCandidate
      - id: has_comment
        type: derived
        logic: "CASE WHEN LTRIM(RTRIM(Comment)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [commented, has reason, explained change]
        role: SliceKey
      - id: is_anonymous_actor
        type: derived
        logic: "CASE WHEN UserId IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [system action flag, unattributed flag, null user flag]
        role: SliceKey
      - id: text_length_band
        type: derived
        logic: "CASE WHEN Text IS NULL THEN 'No Text' WHEN LENGTH(CAST(Text AS TEXT)) < 500 THEN 'Short (<500)' WHEN LENGTH(CAST(Text AS TEXT)) < 2000 THEN 'Medium (500-1999)' WHEN LENGTH(CAST(Text AS TEXT)) < 5000 THEN 'Long (2000-4999)' ELSE 'Very Long (5000+)' END"
        synonyms: [content size band, post length group, text size category]
        role: SliceKey
      - id: has_text_content
        type: derived
        logic: "CASE WHEN NOT Text IS NULL AND LTRIM(RTRIM(Text)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [has body, text captured, content present]
        role: SliceKey
      - id: user_display_name
        type: derived
        logic: "UserDisplayName"
        synonyms: [editor name, contributor name, username, display name]
        role: SliceKey
      - id: user_id
        type: derived
        logic: "UserId"
        synonyms: [editor id, contributor id, account id]
        role: MeasureCandidate
      - id: post_id
        type: derived
        logic: "PostId"
        synonyms: [question id, content id, post reference]
        role: MeasureCandidate
      - id: revision_guid
        type: derived
        logic: "RevisionGUID"
        synonyms: [revision id, change batch id, revision group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - Comment (nvarchar)
      - CreationDate (nvarchar)
      - Id (bigint)
      - PostHistoryTypeId (bigint)
      - PostId (bigint)
      - RevisionGUID (nvarchar)
      - Text (nvarchar)
      - UserDisplayName (nvarchar)
      - UserId (bigint)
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
        desc: "Count of all post link records in the table."
      - id: duplicate_link_count
        expr: "SUM(CASE WHEN LinkTypeId = 3 THEN 1 ELSE 0 END)"
        synonyms: [duplicate questions, duplicate posts, marked duplicates]
        desc: "Count of post links where LinkTypeId indicates a duplicate r..."
      - id: standard_link_count
        expr: "SUM(CASE WHEN LinkTypeId = 1 THEN 1 ELSE 0 END)"
        synonyms: [related links, cross-references, linked posts]
        desc: "Count of post links where LinkTypeId indicates a standard, n..."
      - id: duplicate_link_rate
        expr: "CAST(SUM(CASE WHEN LinkTypeId = 3 THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(*), 0)"
        synonyms: [duplicate percentage, duplicate ratio, duplicate share]
        desc: "Share of all post links that are duplicate links."
      - id: distinct_source_posts
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with outgoing links, linking posts, unique source posts]
        desc: "Number of unique posts that initiate at least one link to an..."
      - id: distinct_related_posts
        expr: "COUNT(DISTINCT RelatedPostId)"
        synonyms: [unique target posts, linked-to posts, referenced posts]
        desc: "Number of unique target posts that are linked to by at least..."
      - id: avg_links_per_source_post
        expr: "CAST(COUNT(*) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [links per post, average outgoing links, link density]
        desc: "Average number of post links created per distinct source pos..."
      - id: self_referencing_link_count
        expr: "SUM(CASE WHEN PostId = RelatedPostId THEN 1 ELSE 0 END)"
        synonyms: [self links, circular links, same-post links]
        desc: "Count of post links where the source post and the related po..."
      - id: unparseable_creation_date_count
        expr: "SUM(CASE WHEN DATETIME(CreationDate) IS NULL THEN 1 ELSE 0 END)"
        synonyms: [invalid dates, bad timestamps, date quality issues]
        desc: "Count of post links whose CreationDate text cannot be conver..."
    dimensions:
      - id: LinkTypeId
        type: physical
        column: "LinkTypeId"
        column_in_sql: "LinkTypeId"
        synonyms: [link type code, relationship type, link category]
        role: MeasureCandidate
      - id: link_type_group
        type: derived
        logic: "CASE WHEN LinkTypeId = 3 THEN 'Duplicate' WHEN LinkTypeId = 1 THEN 'Standard Link' ELSE 'Other' END"
        synonyms: [link category, relationship type, link kind]
        role: SliceKey
      - id: is_duplicate_link
        type: derived
        logic: "CASE WHEN LinkTypeId = 3 THEN 1 ELSE 0 END"
        synonyms: [duplicate flag, is duplicate, duplicate indicator]
        role: MeasureCandidate
      - id: is_self_referencing_link
        type: derived
        logic: "CASE WHEN PostId = RelatedPostId THEN 1 ELSE 0 END"
        synonyms: [self link flag, circular link indicator]
        role: MeasureCandidate
      - id: link_creation_datetime
        type: derived
        logic: "DATETIME(CreationDate)"
        synonyms: [link timestamp, link created at, link date and time]
        role: TimeIndex
      - id: link_creation_date
        type: derived
        logic: "DATE(DATETIME(CreationDate))"
        synonyms: [link day, link date, date linked]
        role: TimeIndex
      - id: link_creation_year
        type: derived
        logic: "YEAR(DATE(DATETIME(CreationDate)))"
        synonyms: [year linked, link year]
        role: MeasureCandidate
      - id: link_creation_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', DATETIME(CreationDate))"
        synonyms: [link month, monthly link period, year month linked]
        role: SliceKey
      - id: source_post_id
        type: derived
        logic: "PostId"
        synonyms: [origin post id, from post id, linking post id]
        role: MeasureCandidate
      - id: target_post_id
        type: derived
        logic: "RelatedPostId"
        synonyms: [related post id, to post id, linked post id]
        role: MeasureCandidate
      - id: has_related_post
        type: derived
        logic: "CASE WHEN NOT RelatedPostId IS NULL THEN 1 ELSE 0 END"
        synonyms: [has target, target present flag]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - CreationDate (nvarchar)
      - Id (bigint)
      - LinkTypeId (bigint)
      - PostId (bigint)
      - RelatedPostId (bigint)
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
        synonyms: [favorites, bookmark count, saves]
        desc: "The number of times users have marked the post as a favorite..."
      - id: CommentCount
        expr: "SUM(CommentCount)"
        synonyms: [number of comments, comments, discussion count]
        desc: "The total number of comments received on the post."
      - id: AnswerCount
        expr: "SUM(AnswerCount)"
        synonyms: [number of answers, answers, reply count]
        desc: "The total number of answers submitted to the question post."
      - id: ViewCount
        expr: "SUM(ViewCount)"
        synonyms: [views, page views, impressions]
        desc: "The number of times the post has been viewed."
      - id: Score
        expr: "SUM(Score)"
        synonyms: [vote score, net votes, rating]
        desc: "The net community vote score for the post, calculated as upv..."
      - id: total_posts
        expr: "COUNT(Id)"
        synonyms: [post count, number of posts, content volume, total contributions]
        desc: "Count of all post records, including questions, answers, and..."
      - id: total_questions
        expr: "COUNT(CASE WHEN PostTypeId = 1 THEN Id END)"
        synonyms: [question count, number of questions, questions asked]
        desc: "Count of posts classified as questions (PostTypeId = 1)."
      - id: total_answers
        expr: "COUNT(CASE WHEN PostTypeId = 2 THEN Id END)"
        synonyms: [answer count, number of answers, answers submitted]
        desc: "Count of posts classified as answers (PostTypeId = 2)."
      - id: total_views
        expr: "SUM(ViewCount)"
        synonyms: [views, page views, post views, total impressions]
        desc: "Sum of view counts across all posts."
      - id: average_views_per_post
        expr: "AVG(CAST(ViewCount AS REAL(18, 2)))"
        synonyms: [avg views, mean views per post, average post reach]
        desc: "Average number of views per post."
      - id: total_score
        expr: "SUM(Score)"
        synonyms: [net votes, total votes, community score sum, total upvotes net]
        desc: "Net community vote score summed across all posts (upvotes mi..."
      - id: average_score_per_post
        expr: "AVG(CAST(Score AS REAL(18, 2)))"
        synonyms: [avg score, mean vote score, average rating]
        desc: "Average net vote score per post."
      - id: total_favorites
        expr: "SUM(FavoriteCount)"
        synonyms: [favorite count, bookmarks, total favourites, saves]
        desc: "Sum of times users marked posts as favorites."
      - id: total_comments
        expr: "SUM(CommentCount)"
        synonyms: [comment count, discussion volume, number of comments]
        desc: "Sum of comments received across all posts."
      - id: average_comments_per_post
        expr: "AVG(CAST(CommentCount AS REAL(18, 2)))"
        synonyms: [avg comments, comment intensity, mean comments per post]
        desc: "Average number of comments per post."
      - id: average_answers_per_question
        expr: "AVG(CASE WHEN PostTypeId = 1 THEN CAST(AnswerCount AS REAL(18, 2)) END)"
        synonyms: [answers per question, avg answer count, answer density, response depth]
        desc: "Average number of answers received per question, based on th..."
      - id: questions_with_accepted_answer
        expr: "COUNT(CASE WHEN PostTypeId = 1 AND NOT AcceptedAnswerId IS NULL THEN Id END)"
        synonyms: [resolved questions, accepted answer count, solved questions]
        desc: "Count of question posts that have an accepted answer."
      - id: accepted_answer_rate
        expr: "CAST(COUNT(CASE WHEN PostTypeId = 1 AND NOT AcceptedAnswerId IS NULL THEN Id END) AS REAL(18, 4)) / NULLIF(COUNT(CASE WHEN PostTypeId = 1 THEN Id END), 0)"
        synonyms: [solve rate, question resolution rate, acceptance rate]
        desc: "Share of questions that have an accepted answer. Returns a v..."
      - id: unanswered_questions
        expr: "COUNT(CASE WHEN PostTypeId = 1 AND (AnswerCount = 0 OR AnswerCount IS NULL) THEN Id END)"
        synonyms: [zero-answer questions, questions without answers, open questions]
        desc: "Count of question posts that have zero answers."
      - id: unanswered_question_rate
        expr: "CAST(COUNT(CASE WHEN PostTypeId = 1 AND (AnswerCount = 0 OR AnswerCount IS NULL) THEN Id END) AS REAL(18, 4)) / NULLIF(COUNT(CASE WHEN PostTypeId = 1 THEN Id END), 0)"
        synonyms: [no-answer rate, response gap rate, unanswered share]
        desc: "Share of questions that have zero answers. Returns a value b..."
      - id: closed_posts
        expr: "COUNT(CASE WHEN NOT ClosedDate IS NULL THEN Id END)"
        synonyms: [closed count, locked posts, closed content]
        desc: "Count of posts that have a closed date, meaning they no long..."
      - id: community_owned_posts
        expr: "COUNT(CASE WHEN NOT CommunityOwnedDate IS NULL THEN Id END)"
        synonyms: [wiki posts, community wiki count]
        desc: "Count of posts marked as community owned."
      - id: distinct_contributors
        expr: "COUNT(DISTINCT OwnerUserId)"
        synonyms: [active authors, unique posters, contributor count, active users]
        desc: "Number of unique users who own at least one post."
      - id: distinct_editors
        expr: "COUNT(DISTINCT LastEditorUserId)"
        synonyms: [unique editors, active editors, moderators editing content]
        desc: "Number of unique users who have made the most recent edit on..."
      - id: posts_per_contributor
        expr: "CAST(COUNT(Id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT OwnerUserId), 0)"
        synonyms: [posts per author, contribution intensity, average posts per user]
        desc: "Average number of posts per distinct owner."
    dimensions:
      - id: Tags
        type: physical
        column: "Tags"
        column_in_sql: "Tags"
        synonyms: [topic tags, labels, keywords]
        role: SliceKey
      - id: PostTypeId
        type: physical
        column: "PostTypeId"
        column_in_sql: "PostTypeId"
        synonyms: [post type, content type code, post category]
        role: MeasureCandidate
      - id: post_type_group
        type: derived
        logic: "CASE WHEN PostTypeId = 1 THEN 'Question' WHEN PostTypeId = 2 THEN 'Answer' ELSE 'Other' END"
        synonyms: [content type, post category, contribution type, post kind]
        role: SliceKey
      - id: creation_year
        type: derived
        logic: "YEAR(DATE(CAST(CreaionDate AS TIMESTAMP)))"
        synonyms: [year posted, post year, annual cohort]
        role: MeasureCandidate
      - id: creation_quarter
        type: derived
        logic: "CAST(YEAR(DATE(CAST(CreaionDate AS TIMESTAMP))) AS TEXT(4)) + '-Q' + CAST(EXTRACT(QUARTER FROM CAST(CreaionDate AS TIMESTAMP)) AS TEXT(1))"
        synonyms: [quarter posted, quarterly period, fiscal quarter]
        role: SliceKey
      - id: creation_month
        type: derived
        logic: "STRFTIME('%Y-%m', CAST(CreaionDate AS TIMESTAMP))"
        synonyms: [posting month, monthly period, month posted]
        role: SliceKey
      - id: creation_day_of_week
        type: derived
        logic: "STRFTIME('%A', CAST(CreaionDate AS TIMESTAMP))"
        synonyms: [weekday posted, posting weekday, day posted]
        role: SliceKey
      - id: creation_hour_of_day
        type: derived
        logic: "EXTRACT(HOUR FROM CAST(CreaionDate AS TIMESTAMP))"
        synonyms: [posting hour, time of day, hourly activity]
        role: MeasureCandidate
      - id: primary_tag
        type: derived
        logic: "CASE WHEN Tags IS NULL OR INSTR(Tags, '>') = 0 THEN NULL ELSE SUBSTRING(Tags, 2, INSTR(Tags, '>') - 2) END"
        synonyms: [main topic, topic, primary category, lead tag]
        role: SliceKey
      - id: tag_count
        type: derived
        logic: "CASE WHEN Tags IS NULL THEN 0 ELSE LENGTH(CAST(Tags AS TEXT)) - LENGTH(CAST(REPLACE(Tags, '>', '') AS TEXT)) END"
        synonyms: [number of tags, tag cardinality, topic breadth]
        role: MeasureCandidate
      - id: has_accepted_answer
        type: derived
        logic: "CASE WHEN NOT AcceptedAnswerId IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [solved flag, accepted flag, resolved status]
        role: SliceKey
      - id: answer_count_band
        type: derived
        logic: "CASE WHEN AnswerCount IS NULL OR AnswerCount = 0 THEN '0' WHEN AnswerCount = 1 THEN '1' WHEN AnswerCount BETWEEN 2 AND 3 THEN '2-3' WHEN AnswerCount BETWEEN 4 AND 5 THEN '4-5' ELSE '6+' END"
        synonyms: [response volume band, answer bucket, answer tier]
        role: SliceKey
      - id: score_band
        type: derived
        logic: "CASE WHEN Score < 0 THEN 'Negative' WHEN Score = 0 THEN 'Zero' WHEN Score BETWEEN 1 AND 5 THEN 'Low (1-5)' WHEN Score BETWEEN 6 AND 20 THEN 'Medium (6-20)' ELSE 'High (21+)' END"
        synonyms: [vote band, rating tier, quality tier, popularity band]
        role: SliceKey
      - id: view_count_band
        type: derived
        logic: "CASE WHEN ViewCount IS NULL OR ViewCount < 100 THEN '0-99' WHEN ViewCount < 1000 THEN '100-999' WHEN ViewCount < 10000 THEN '1K-9.9K' ELSE '10K+' END"
        synonyms: [traffic band, reach tier, attention level]
        role: SliceKey
      - id: post_status
        type: derived
        logic: "CASE WHEN NOT ClosedDate IS NULL THEN 'Closed' WHEN NOT CommunityOwnedDate IS NULL THEN 'Community Owned' ELSE 'Open' END"
        synonyms: [moderation status, content state, lifecycle state]
        role: SliceKey
      - id: is_edited
        type: derived
        logic: "CASE WHEN NOT LastEditDate IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [edited flag, revised content, has been modified]
        role: SliceKey
      - id: is_orphan_answer
        type: derived
        logic: "CASE WHEN PostTypeId = 2 AND ParentId IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [detached answer, unlinked answer, missing parent]
        role: SliceKey
      - id: owner_display_name
        type: derived
        logic: "OwnerDisplayName"
        synonyms: [author name, poster name, contributor name]
        role: SliceKey
      - id: last_editor_display_name
        type: derived
        logic: "LastEditorDisplayName"
        synonyms: [last modifier, editor name, moderator name]
        role: SliceKey
      - id: title_length_band
        type: derived
        logic: "CASE WHEN Title IS NULL THEN 'Missing' WHEN LENGTH(CAST(Title AS TEXT)) < 40 THEN 'Short (<40)' WHEN LENGTH(CAST(Title AS TEXT)) <= 80 THEN 'Medium (40-80)' ELSE 'Long (>80)' END"
        synonyms: [title size, headline length, subject length band]
        role: SliceKey
      - id: response_time_band_source_year
        type: derived
        logic: "YEAR(DATE(CAST(LasActivityDate AS TIMESTAMP)))"
        synonyms: [activity year, last active year, recency year]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - AcceptedAnswerId (bigint)
      - AnswerCount (bigint)
      - Body (nvarchar)
      - ClosedDate (nvarchar)
      - CommentCount (bigint)
      - CommunityOwnedDate (nvarchar)
      - CreaionDate (nvarchar)
      - FavoriteCount (bigint)
      - Id (bigint)
      - LasActivityDate (nvarchar)
      - LastEditDate (nvarchar)
      - LastEditorDisplayName (nvarchar)
      - LastEditorUserId (bigint)
      - OwnerDisplayName (nvarchar)
      - OwnerUserId (bigint)
      - ParentId (bigint)
      - PostTypeId (bigint)
      - Score (bigint)
      - Tags (nvarchar)
      - Title (nvarchar)
      - ViewCount (bigint)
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
        synonyms: [usage count, tag count, frequency, post count]
        desc: "The number of times a tag has been used across posts."
      - id: total_tag_usage
        expr: "SUM(\"Count\")"
        synonyms: [total tag applications, overall tag volume, total tag count]
        desc: "Sum of the number of times all tags have been used across po..."
      - id: tag_count
        expr: "COUNT(Id)"
        synonyms: [number of tags, total tags, tag records]
        desc: "Number of tag records in the table."
      - id: distinct_tag_names
        expr: "COUNT(DISTINCT TagName)"
        synonyms: [unique tags, distinct tag labels, unique tag names]
        desc: "Number of unique tag text labels."
      - id: avg_tag_usage
        expr: "AVG(CAST(\"Count\" AS REAL))"
        synonyms: [average tag popularity, mean tag usage, avg uses per tag]
        desc: "Average number of times a tag has been used across posts."
      - id: max_tag_usage
        expr: "MAX(\"Count\")"
        synonyms: [peak tag usage, most used tag count, maximum tag popularity]
        desc: "Highest usage count among all tags."
      - id: tags_with_wiki_post
        expr: "COUNT(WikiPostId)"
        synonyms: [documented tags, tags with wiki, wiki-described tags]
        desc: "Number of tags that have an associated wiki post describing ..."
      - id: tags_with_excerpt_post
        expr: "COUNT(ExcerptPostId)"
        synonyms: [tags with summary, tags with excerpt, summarized tags]
        desc: "Number of tags that have an associated excerpt post providin..."
      - id: pct_tags_with_wiki_post
        expr: "CAST(COUNT(WikiPostId) AS REAL) / NULLIF(COUNT(Id), 0)"
        synonyms: [wiki coverage rate, tag documentation rate, percent documented tags]
        desc: "Share of tags that have an associated wiki post."
      - id: unused_tag_count
        expr: "SUM(CASE WHEN \"Count\" IS NULL OR \"Count\" = 0 THEN 1 ELSE 0 END)"
        synonyms: [zero-use tags, dormant tags, inactive tags]
        desc: "Number of tags with a usage count of zero or missing."
    dimensions:
      - id: TagName
        type: physical
        column: "TagName"
        column_in_sql: "TagName"
        synonyms: [tag, tag label, topic name]
        role: SliceKey
      - id: tag_name
        type: derived
        logic: "TagName"
        synonyms: [tag, topic, tag label, topic label]
        role: SliceKey
      - id: has_wiki_post
        type: derived
        logic: "CASE WHEN NOT WikiPostId IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [documented flag, has wiki, wiki available]
        role: SliceKey
      - id: has_excerpt_post
        type: derived
        logic: "CASE WHEN NOT ExcerptPostId IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [has summary, excerpt available, summary flag]
        role: SliceKey
      - id: documentation_status
        type: derived
        logic: "CASE WHEN NOT WikiPostId IS NULL AND NOT ExcerptPostId IS NULL THEN 'Fully Documented' WHEN NOT WikiPostId IS NULL OR NOT ExcerptPostId IS NULL THEN 'Partially Documented' ELSE 'Undocumented' END"
        synonyms: [content completeness, documentation coverage, doc status]
        role: SliceKey
      - id: usage_tier
        type: derived
        logic: "CASE WHEN \"Count\" >= 1000 THEN 'Very High' WHEN \"Count\" >= 100 THEN 'High' WHEN \"Count\" >= 10 THEN 'Medium' WHEN \"Count\" >= 1 THEN 'Low' ELSE 'Unused' END"
        synonyms: [popularity tier, usage band, tag popularity category]
        role: SliceKey
      - id: tag_name_first_letter
        type: derived
        logic: "UPPER(LEFT(CAST(TagName AS TEXT), 1))"
        synonyms: [alphabet group, tag initial, starting letter]
        role: SliceKey
      - id: tag_name_length
        type: derived
        logic: "LENGTH(CAST(TagName AS TEXT))"
        synonyms: [label length, tag character count]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - Count (bigint)
      - ExcerptPostId (bigint)
      - Id (bigint)
      - TagName (nvarchar)
      - WikiPostId (bigint)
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
        synonyms: [reputation score, user rating, karma]
        desc: "The numeric reputation score the user has earned through com..."
      - id: total_users
        expr: "COUNT(Id)"
        synonyms: [member count, total members, registered users, user count]
        desc: "Count of all registered user records in the users table."
      - id: distinct_user_accounts
        expr: "COUNT(DISTINCT AccountId)"
        synonyms: [unique accounts, distinct accounts, linked accounts]
        desc: "Count of unique platform account IDs linked to users."
      - id: new_users_last_30_days
        expr: "COUNT(CASE WHEN STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f') >= DATE(CURRENT_TIMESTAMP, '-30 DAY') THEN Id END)"
        synonyms: [recent sign-ups, new members 30d, 30-day acquisition, new registrations last month]
        desc: "Count of users whose account was created within the last 30 ..."
      - id: active_users_last_30_days
        expr: "COUNT(CASE WHEN STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f') >= DATE(CURRENT_TIMESTAMP, '-30 DAY') THEN Id END)"
        synonyms: [monthly active users, MAU, active members 30d, recently active users]
        desc: "Count of users whose last access date falls within the last ..."
      - id: active_user_rate
        expr: "CAST(COUNT(CASE WHEN STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f') >= DATE(CURRENT_TIMESTAMP, '-30 DAY') THEN Id END) AS REAL) / NULLIF(COUNT(Id), 0)"
        synonyms: [activity rate, engagement rate, percent active users, active membership ratio]
        desc: "Share of all users who were active in the last 30 days."
      - id: total_reputation
        expr: "SUM(Reputation)"
        synonyms: [community reputation, total reputation points, sum of reputation]
        desc: "Sum of reputation scores earned by all users."
      - id: avg_reputation_per_user
        expr: "AVG(CAST(Reputation AS REAL))"
        synonyms: [average reputation, mean reputation, reputation per member]
        desc: "Mean reputation score across users."
      - id: total_upvotes
        expr: "SUM(UpVotes)"
        synonyms: [upvotes given, positive votes cast, up votes]
        desc: "Sum of upvotes cast by users on posts."
      - id: total_downvotes
        expr: "SUM(DownVotes)"
        synonyms: [downvotes given, negative votes cast, down votes]
        desc: "Sum of downvotes cast by users on posts."
      - id: net_votes_cast
        expr: "SUM(UpVotes) - SUM(DownVotes)"
        synonyms: [net voting balance, vote balance, upvotes minus downvotes]
        desc: "Total upvotes minus total downvotes cast by users."
      - id: upvote_ratio
        expr: "CAST(SUM(UpVotes) AS REAL) / NULLIF(SUM(UpVotes) + SUM(DownVotes), 0)"
        synonyms: [positive vote share, upvote percentage, approval rate of votes]
        desc: "Proportion of all votes cast that were upvotes."
      - id: total_profile_views
        expr: "SUM(Views)"
        synonyms: [profile impressions, profile visits, total views]
        desc: "Sum of times user profiles have been viewed."
      - id: avg_profile_views_per_user
        expr: "AVG(CAST(Views AS REAL))"
        synonyms: [average profile views, views per member]
        desc: "Mean number of profile views per user."
      - id: avg_age
        expr: "AVG(CAST(Age AS REAL))"
        synonyms: [mean member age, average member age]
        desc: "Mean self-reported age across users who provided an age. Agg..."
      - id: users_with_location
        expr: "COUNT(CASE WHEN NOT NULLIF(LTRIM(RTRIM(Location)), '') IS NULL THEN Id END)"
        synonyms: [located users, users with geography, profiles with location]
        desc: "Count of users who listed a non-blank location in their prof..."
      - id: users_with_website
        expr: "COUNT(CASE WHEN NOT NULLIF(LTRIM(RTRIM(WebsiteUrl)), '') IS NULL THEN Id END)"
        synonyms: [users with homepage, profiles with website, users with personal site]
        desc: "Count of users who listed a website URL in their profile."
      - id: profile_completeness_rate
        expr: "CAST(SUM(CASE WHEN NOT NULLIF(LTRIM(RTRIM(Location)), '') IS NULL AND NOT NULLIF(LTRIM(RTRIM(WebsiteUrl)), '') IS NULL AND NOT NULLIF(LTRIM(RTRIM(AboutMe)), '') IS NULL AND NOT NULLIF(LTRIM(RTRIM(ProfileImageUrl)), '') IS NULL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(Id), 0)"
        synonyms: [profile fill rate, complete profile share, profile completion]
        desc: "Share of users who filled in location, website, about me, an..."
    dimensions:
      - id: Location
        type: physical
        column: "Location"
        column_in_sql: "Location"
        synonyms: [user location, city, region]
        role: SliceKey
      - id: user_id
        type: derived
        logic: "Id"
        synonyms: [member ID, user key, surrogate user ID]
        role: MeasureCandidate
      - id: account_id
        type: derived
        logic: "AccountId"
        synonyms: [platform account ID, linked account key]
        role: MeasureCandidate
      - id: has_location_flag
        type: derived
        logic: "CASE WHEN NOT NULLIF(LTRIM(RTRIM(Location)), '') IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [location provided, has geography]
        role: SliceKey
      - id: has_website_flag
        type: derived
        logic: "CASE WHEN NOT NULLIF(LTRIM(RTRIM(WebsiteUrl)), '') IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [website provided, has homepage]
        role: SliceKey
      - id: has_profile_image_flag
        type: derived
        logic: "CASE WHEN NOT NULLIF(LTRIM(RTRIM(ProfileImageUrl)), '') IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [has avatar, profile picture provided]
        role: SliceKey
      - id: has_about_me_flag
        type: derived
        logic: "CASE WHEN NOT NULLIF(LTRIM(RTRIM(AboutMe)), '') IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [has bio, biography provided]
        role: SliceKey
      - id: creation_date
        type: derived
        logic: "DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))"
        synonyms: [sign-up date, join date, registration date, member since]
        role: TimeIndex
      - id: creation_month
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))), MONTH(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))), 1)"
        synonyms: [sign-up month, join month, registration month, monthly cohort]
        role: TimeIndex
      - id: creation_year
        type: derived
        logic: "YEAR(DATE(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f')))"
        synonyms: [sign-up year, join year, acquisition cohort year]
        role: MeasureCandidate
      - id: last_access_date
        type: derived
        logic: "DATE(STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f'))"
        synonyms: [last seen date, last login date, last active date]
        role: TimeIndex
      - id: tenure_band
        type: derived
        logic: "CASE WHEN STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f') IS NULL THEN 'Unknown' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))) AS INTEGER) < 365 THEN '0-1 Year' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))) AS INTEGER) < 1095 THEN '1-3 Years' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(STR_TO_TIME(CreationDate, '%Y-%m-%dT%H:%M:%S.%f'))) AS INTEGER) < 1825 THEN '3-5 Years' ELSE '5+ Years' END"
        synonyms: [account age group, membership tenure, cohort age]
        role: SliceKey
      - id: activity_status
        type: derived
        logic: "CASE WHEN STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f') IS NULL THEN 'Unknown' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f'))) AS INTEGER) <= 30 THEN 'Active' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f'))) AS INTEGER) <= 180 THEN 'Dormant' ELSE 'Inactive' END"
        synonyms: [engagement status, membership activity, user activity segment, active or dormant]
        role: SliceKey
      - id: recency_band
        type: derived
        logic: "CASE WHEN STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f') IS NULL THEN 'Unknown' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f'))) AS INTEGER) <= 7 THEN '0-7 Days' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f'))) AS INTEGER) <= 30 THEN '8-30 Days' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f'))) AS INTEGER) <= 90 THEN '31-90 Days' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(STR_TO_TIME(LastAccessDate, '%Y-%m-%dT%H:%M:%S.%f'))) AS INTEGER) <= 365 THEN '91-365 Days' ELSE 'Over 365 Days' END"
        synonyms: [days since last visit, last seen bucket, retention recency]
        role: SliceKey
      - id: reputation_band
        type: derived
        logic: "CASE WHEN Reputation IS NULL THEN 'Unknown' WHEN Reputation <= 1 THEN '1' WHEN Reputation < 100 THEN '2-99' WHEN Reputation < 1000 THEN '100-999' WHEN Reputation < 10000 THEN '1K-9.9K' ELSE '10K+' END"
        synonyms: [reputation tier, reputation level, contributor level]
        role: SliceKey
      - id: engagement_tier
        type: derived
        logic: "CASE WHEN COALESCE(UpVotes, 0) + COALESCE(DownVotes, 0) = 0 THEN 'No Votes' WHEN COALESCE(UpVotes, 0) + COALESCE(DownVotes, 0) < 10 THEN 'Light' WHEN COALESCE(UpVotes, 0) + COALESCE(DownVotes, 0) < 100 THEN 'Moderate' ELSE 'Heavy' END"
        synonyms: [voting engagement level, participation tier, voter segment]
        role: SliceKey
      - id: voting_style
        type: derived
        logic: "CASE WHEN COALESCE(UpVotes, 0) + COALESCE(DownVotes, 0) = 0 THEN 'No Votes' WHEN CAST(UpVotes AS REAL) / NULLIF(UpVotes + DownVotes, 0) >= 0.7 THEN 'Upvote Leaning' WHEN CAST(UpVotes AS REAL) / NULLIF(UpVotes + DownVotes, 0) <= 0.3 THEN 'Downvote Leaning' ELSE 'Balanced' END"
        synonyms: [vote direction, voting behavior, up or down voter]
        role: SliceKey
      - id: profile_views_band
        type: derived
        logic: "CASE WHEN COALESCE(Views, 0) = 0 THEN '0' WHEN Views < 100 THEN '1-99' WHEN Views < 1000 THEN '100-999' WHEN Views < 10000 THEN '1K-9.9K' ELSE '10K+' END"
        synonyms: [profile popularity, view tier, profile visibility band]
        role: SliceKey
      - id: age_band
        type: derived
        logic: "CASE WHEN Age IS NULL OR Age <= 0 THEN 'Unknown' WHEN Age < 18 THEN 'Under 18' WHEN Age < 25 THEN '18-24' WHEN Age < 35 THEN '25-34' WHEN Age < 45 THEN '35-44' WHEN Age < 55 THEN '45-54' WHEN Age < 65 THEN '55-64' ELSE '65+' END"
        synonyms: [age group, age bracket, demographic age segment]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - AboutMe (nvarchar)
      - AccountId (bigint)
      - Age (bigint)
      - CreationDate (nvarchar)
      - DisplayName (nvarchar)
      - DownVotes (bigint)
      - Id (bigint)
      - LastAccessDate (nvarchar)
      - Location (nvarchar)
      - ProfileImageUrl (nvarchar)
      - Reputation (bigint)
      - UpVotes (bigint)
      - Views (bigint)
      - WebsiteUrl (nvarchar)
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
        desc: "The reward amount offered on a post to incentivize answers, ..."
      - id: total_votes
        expr: "COUNT(Id)"
        synonyms: [vote count, total engagement volume, number of votes, vote volume]
        desc: "Count of all vote records cast on posts."
      - id: distinct_voters
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique voters, active voters, voting users, unique voting users]
        desc: "Count of unique users who cast at least one vote. Excludes n..."
      - id: distinct_voted_posts
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with votes, unique posts voted, engaged posts, voted content count]
        desc: "Count of unique posts that received at least one vote."
      - id: votes_per_voter
        expr: "CAST(COUNT(Id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [average votes per user, voting intensity, votes per active voter]
        desc: "Average number of votes cast per distinct voting user."
      - id: votes_per_post
        expr: "CAST(COUNT(Id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [average votes per post, post vote density, votes per content item]
        desc: "Average number of votes received per distinct voted post."
      - id: upvote_count
        expr: "SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END)"
        synonyms: [upvotes, positive votes, likes, up votes]
        desc: "Count of votes with VoteTypeId 2, assumed to represent upvot..."
      - id: downvote_count
        expr: "SUM(CASE WHEN VoteTypeId = 3 THEN 1 ELSE 0 END)"
        synonyms: [downvotes, negative votes, dislikes, down votes]
        desc: "Count of votes with VoteTypeId 3, assumed to represent downv..."
      - id: upvote_ratio
        expr: "CAST(SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(Id), 0)"
        synonyms: [positive feedback rate, upvote share, approval rate, positive vote percentage]
        desc: "Share of votes that are upvotes, calculated as upvotes divid..."
      - id: accepted_answer_votes
        expr: "SUM(CASE WHEN VoteTypeId = 1 THEN 1 ELSE 0 END)"
        synonyms: [accepted answers, answer acceptances, accepted marks]
        desc: "Count of votes with VoteTypeId 1, assumed to represent accep..."
      - id: total_bounty_amount
        expr: "SUM(BountyAmount)"
        synonyms: [total bounty, bounty points, reward total, reputation offered]
        desc: "Sum of bounty reward amounts offered across votes, typically..."
      - id: average_bounty_amount
        expr: "AVG(CAST(BountyAmount AS REAL(18, 4)))"
        synonyms: [mean bounty, average reward, avg bounty points]
        desc: "Average bounty reward amount across votes that have a bounty..."
      - id: bounty_vote_count
        expr: "COUNT(CASE WHEN BountyAmount > 0 THEN Id END)"
        synonyms: [bounties offered, bounty count, votes with bounty]
        desc: "Count of votes that carry a positive bounty amount."
    dimensions:
      - id: VoteTypeId
        type: physical
        column: "VoteTypeId"
        column_in_sql: "VoteTypeId"
        synonyms: [vote type, vote category, vote code]
        role: MeasureCandidate
      - id: vote_type_label
        type: derived
        logic: "CASE WHEN VoteTypeId = 1 THEN 'Accepted Answer' WHEN VoteTypeId = 2 THEN 'Upvote' WHEN VoteTypeId = 3 THEN 'Downvote' WHEN VoteTypeId = 4 THEN 'Offensive Flag' WHEN VoteTypeId = 5 THEN 'Favorite' WHEN VoteTypeId = 6 THEN 'Close' WHEN VoteTypeId = 7 THEN 'Reopen' WHEN VoteTypeId = 8 THEN 'Bounty Start' WHEN VoteTypeId = 9 THEN 'Bounty Close' WHEN VoteTypeId = 10 THEN 'Deletion' WHEN VoteTypeId = 11 THEN 'Undeletion' WHEN VoteTypeId = 12 THEN 'Spam' WHEN VoteTypeId = 15 THEN 'Show' WHEN VoteTypeId = 16 THEN 'Dismiss' ELSE 'Other' END"
        synonyms: [vote category, vote kind, vote action, feedback type]
        role: SliceKey
      - id: vote_sentiment_group
        type: derived
        logic: "CASE WHEN VoteTypeId IN (1, 2) THEN 'Positive' WHEN VoteTypeId = 3 THEN 'Negative' ELSE 'Other' END"
        synonyms: [feedback sentiment, vote polarity, positive negative group, content value signal]
        role: SliceKey
      - id: vote_date
        type: derived
        logic: "DATE(DATETIME(CreationDate))"
        synonyms: [vote day, activity date, engagement date, date of vote]
        role: TimeIndex
      - id: vote_year
        type: derived
        logic: "YEAR(DATE(DATETIME(CreationDate)))"
        synonyms: [year, vote calendar year, annual period]
        role: MeasureCandidate
      - id: vote_month
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(DATETIME(CreationDate))), MONTH(DATE(DATETIME(CreationDate))), 1)"
        synonyms: [month, monthly period, vote month start]
        role: TimeIndex
      - id: vote_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(DATETIME(CreationDate))), '-Q', EXTRACT(QUARTER FROM DATETIME(CreationDate)))"
        synonyms: [quarter, fiscal quarter, quarterly period]
        role: SliceKey
      - id: vote_day_of_week
        type: derived
        logic: "STRFTIME('%A', CAST(DATETIME(CreationDate) AS TIMESTAMP))"
        synonyms: [weekday, day name, day of week]
        role: SliceKey
      - id: vote_hour_of_day
        type: derived
        logic: "EXTRACT(HOUR FROM DATETIME(CreationDate))"
        synonyms: [hour, time of day, peak hour]
        role: MeasureCandidate
      - id: has_bounty
        type: derived
        logic: "CASE WHEN BountyAmount > 0 THEN 'Bounty' ELSE 'No Bounty' END"
        synonyms: [bounty flag, bounty indicator, bounty status]
        role: SliceKey
      - id: bounty_amount_band
        type: derived
        logic: "CASE WHEN BountyAmount IS NULL OR BountyAmount = 0 THEN 'None' WHEN BountyAmount BETWEEN 1 AND 50 THEN 'Small' WHEN BountyAmount BETWEEN 51 AND 100 THEN 'Medium' WHEN BountyAmount BETWEEN 101 AND 250 THEN 'Large' ELSE 'Very Large' END"
        synonyms: [bounty tier, reward band, bounty size group]
        role: SliceKey
      - id: voter_type
        type: derived
        logic: "CASE WHEN UserId IS NULL THEN 'Anonymous' ELSE 'Registered' END"
        synonyms: [user type, voter category, anonymous vs registered]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - BountyAmount (bigint)
      - CreationDate (nvarchar)
      - Id (bigint)
      - PostId (bigint)
      - UserId (bigint)
      - VoteTypeId (bigint)
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON votes.UserId = users.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON votes.PostId = posts.Id"
        cardinality: many_to_one
