semantic_models:
  - table_name: badges
    name: "Community Member Badge Awards"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Date (nvarchar) · award timestamp stored as text
        observed: 79,851 rows, 0% empty, 65,586 distinct, range 2010-07-19 19:39:07.0 .. 2014-09-14 02:31:28.0, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text in YYYY-MM-DD hh:mm:ss format; cast to datetime before date arithmetic or range filters.
      - Id (bigint) · row primary key
        observed: 79,851 rows, 0% empty, 79,851 distinct, range 1 .. 92240
        rule: Unique per row; values range to 92240 but there are only 79,851 rows, so IDs have gaps.
      - Name (nvarchar) · badge name or label
        observed: 79,851 rows, 0% empty, 153 distinct
        rule: Only 153 distinct values across 79,851 rows; use for grouping, not as a unique key.
      - UserId (bigint) · user identifier
        observed: 79,851 rows, 0% empty, 25,078 distinct
        rule: 25,078 distinct users across 79,851 rows; use COUNT(DISTINCT) for per-user totals.
        points to: many rows here → one users row (join users.Id)
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON badges.UserId = users.Id"
        cardinality: many_to_one
    measures:
      - id: total_badges_awarded
        expr: "COUNT(Id)"
        synonyms: [badge count, total awards, number of badges earned, recognition count]
        desc: "Count of badge award records in the table."
      - id: distinct_badge_recipients
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique badge earners, members recognized, unique recipients, users with badges]
        desc: "Count of unique users who have earned at least one badge."
      - id: distinct_badge_types
        expr: "COUNT(DISTINCT Name)"
        synonyms: [number of badge names, badge catalog size awarded, unique achievements]
        desc: "Count of unique badge names awarded."
      - id: avg_badges_per_recipient
        expr: "CAST(COUNT(Id) AS REAL) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [badges per user, average achievements per member, badge depth]
        desc: "Total badges awarded divided by the number of distinct users who earned badges."
      - id: active_award_days
        expr: "COUNT(DISTINCT DATE(LEFT(CAST(Date AS TEXT), 10)))"
        synonyms: [days with awards, active badge days, distinct award dates]
        desc: "Count of distinct calendar days on which at least one badge was awarded, derived from the date portion of the text Date field."
      - id: badges_per_active_day
        expr: "CAST(COUNT(Id) AS REAL) / NULLIF(COUNT(DISTINCT DATE(LEFT(CAST(Date AS TEXT), 10))), 0)"
        synonyms: [daily badge rate, average daily awards, award velocity]
        desc: "Average number of badges awarded on each day that had at least one award."
      - id: distinct_award_timestamps
        expr: "COUNT(DISTINCT Date)"
        synonyms: [unique award times, distinct award moments]
        desc: "Count of unique full date-time values recorded for badge awards."
      - id: repeat_badge_awards
        expr: "COUNT(Id) - COUNT(DISTINCT CONCAT(UserId, '|', Name))"
        synonyms: [duplicate badge awards, repeat achievements, re-awarded badges]
        desc: "Number of badge awards beyond the first time each user earned a given badge name, indicating repeat earning of the same badge."
  - table_name: comments
    name: "Community Post Comments Engagement Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - CreationDate (nvarchar) · creation timestamp stored as text
        observed: 174,285 rows, 0% empty, 174,100 distinct, range 2009-02-02 14:45:19.0 .. 2014-09-14 02:04:27.0, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text in YYYY-MM-DD hh:mm:ss format; cast to datetime before date arithmetic.
      - Id (bigint) · unique comment identifier
        observed: 174,285 rows, 0% empty, 174,285 distinct, range 1 .. 221292
        rule: Unique per row; use it for row-level counts and joins.
      - PostId (bigint) · associated post identifier
        observed: 174,285 rows, 0% empty, 53,416 distinct, range 1 .. 115376
        rule: Not unique per row; many comments share the same post.
        points to: many rows here → one posts row (join posts.Id)
      - Score (bigint) · net votes received
        observed: 174,285 rows, 0% empty, 36 distinct, range 0 .. 90
        rule: Observed range 0 to 90; higher values indicate more votes.
      - Text (nvarchar) · comment body text
        observed: 174,285 rows, 0% empty, 173,566 distinct, range -----  Data ----- .. ΓÖª: Thank you!
        rule: Contains encoding artifacts such as 'ΓÖª', so text may need cleaning before analysis.
      - UserDisplayName (nvarchar) · commenter's public display name
        observed: 174,285 rows, 98.4% empty, 924 distinct
        rule: 98.4% empty, so it is unreliable for identifying users; use UserId instead.
      - UserId (bigint) · commenter's unique user identifier
        observed: 174,285 rows, 1.6% empty, 13,647 distinct
        rule: 1.6% of rows are empty; exclude them when counting distinct users.
        points to: many rows here → one users row (join users.Id)
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON comments.UserId = users.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON comments.PostId = posts.Id"
        cardinality: many_to_one
    measures:
      - id: Score
        expr: "SUM(Score)"
        synonyms: [rating, votes, points]
        desc: "The numeric rating or net votes received by the record."
      - id: comment_count
        expr: "COUNT(Id)"
        synonyms: [total comments, comment volume, number of comments]
        desc: "Total number of comment records."
      - id: active_commenters
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique commenters, distinct commenting users, active users]
        desc: "Distinct count of users who wrote at least one comment, excluding records with no UserId."
      - id: commented_posts
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with comments, discussed posts, active posts]
        desc: "Distinct count of posts that received at least one comment."
      - id: comments_per_post
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [average comments per post, comment density, discussion depth]
        desc: "Average number of comments per post that has at least one comment."
      - id: comments_per_commenter
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [average comments per user, comment frequency per user, commenter activity rate]
        desc: "Average number of comments per distinct commenting user, excluding records with no UserId."
      - id: total_score
        expr: "SUM(Score)"
        synonyms: [total votes, net votes, sum of comment scores]
        desc: "Sum of the score (net votes) received by all comments."
      - id: average_score
        expr: "AVG(CAST(Score AS REAL))"
        synonyms: [mean score, average votes per comment, avg comment rating]
        desc: "Average score (net votes) per comment."
      - id: max_score
        expr: "MAX(Score)"
        synonyms: [top comment score, peak votes, highest rated comment score]
        desc: "Highest score received by any single comment."
      - id: zero_score_comments
        expr: "SUM(CASE WHEN Score = 0 THEN 1 ELSE 0 END)"
        synonyms: [unvoted comments, comments with no votes, zero-vote comments]
        desc: "Number of comments with a score of 0."
      - id: comments_without_user_id
        expr: "SUM(CASE WHEN UserId IS NULL THEN 1 ELSE 0 END)"
        synonyms: [anonymous comments, comments missing user, unattributed comments]
        desc: "Number of comments where UserId is empty."
      - id: comments_with_display_name
        expr: "COUNT(UserDisplayName)"
        synonyms: [named comments, display name populated count]
        desc: "Number of comments that carry a populated UserDisplayName."
  - table_name: postHistory
    name: "Community Post Change History"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Comment (nvarchar) · user's change explanation note
        observed: 303,155 rows, 59.8% empty, 42,792 distinct, range   .. Zoomed in on images
        rule: Free text explaining the reason for the change; about 60% of rows are empty.
      - CreationDate (nvarchar) · event recorded timestamp
        observed: 303,155 rows, 0% empty, 189,959 distinct, range 2009-02-02 14:21:12.0 .. 2014-09-14 02:54:13.0, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text in YYYY-MM-DD hh:mm:ss format; cast before date arithmetic or range filters.
      - Id (bigint) · history record identifier
        observed: 303,155 rows, 0% empty, 303,155 distinct, range 1 .. 386848
        rule: Unique key for each post history row.
      - PostHistoryTypeId (bigint) · history event type code
        observed: 303,155 rows, 0% empty, 25 distinct, range 1 .. 38
        values: '2' (91,974) = Initial post body text recorded; '5' (69,413) = Post body edited after initial creation; '3' (42,921) = Initial tags set when post created; '1' (42,909) = Initial post title recorded; '4' (16,008) = Post title edited after creation; '6' (12,731) = Post tags edited after creation; '25' (10,320) = Post shared on Twitter; '24' (7,017) = Suggested edit approved and applied; '16' (2,193) = Post made community-owned, no reputation earned; '10' (1,798) = Post closed as off-topic or duplicate; '36' (1,476) = Post migrated in from another site; '33' (1,215) = Bounty started on question; '34' (1,043) = Bounty closed; '13' (470) = Previously deleted post restored; '12' (467) = Post deleted by owner or moderator; '38' (274); '14' (219) = Post locked against further edits or answers; '11' (189) = Previously closed post reopened; '8' (174) = Post body reverted to earlier version; '37' (84); '35' (79) = Post migrated away to another site; '7' (49) = Post title reverted to earlier version; '15' (49) = Post unlocked, locks removed; '19' (45) = Post protected from edits by non-trusted users; '9' (38) = Post tags reverted to earlier version
        rule: Codes classify change kind, e.g. 2 = initial body, 5 = body edited, 10 = closed; 25 distinct codes.
      - PostId (bigint) · related post identifier
        observed: 303,155 rows, 0% empty, 91,976 distinct, range 1 .. 115378
        rule: Identifies the post the history event applies to; many events share one post.
        points to: many rows here → one posts row (join posts.Id)
      - RevisionGUID (nvarchar) · revision group identifier
        observed: 303,155 rows, 0% empty, 193,951 distinct, range 00000000-0000-0000-0000-000000000000 .. ffffd732-af8d-4bbf-b781-27eac5afeedd
        rule: Groups rows belonging to the same post revision; not unique per row.
      - Text (nvarchar) · post body at event
        observed: 303,155 rows, 8.1% empty, 250,115 distinct, range                                                             ... .. ΓÇó	Since this is time series data you would be well advised...
        rule: Full post content snapshot at the event time; about 8% of rows are empty.
      - UserDisplayName (nvarchar) · public name of actor
        observed: 303,155 rows, 98.4% empty, 1,153 distinct
        rule: Mostly empty; populated only for some users, so do not rely on it for user counts.
      - UserId (bigint) · actor user identifier
        observed: 303,155 rows, 7% empty, 22,107 distinct, range -1 .. 55746
        rule: About 7% empty; empty likely reflects events without a attributable user.
        points to: many rows here → one users row (join users.Id)
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON postHistory.UserId = users.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON postHistory.PostId = posts.Id"
        cardinality: many_to_one
    measures:
      - id: post_history_event_count
        expr: "COUNT(*)"
        synonyms: [history events, revision count, total post history records, audit events]
        desc: "Total number of post history records, covering every revision, title, tag, body, and moderation event."
      - id: distinct_posts_revised
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with history, unique posts changed, revised post count]
        desc: "Count of distinct posts that have at least one post history event."
      - id: distinct_revisions
        expr: "COUNT(DISTINCT RevisionGUID)"
        synonyms: [unique revisions, revision groups, revision GUID count]
        desc: "Count of distinct revision GUIDs, each grouping one revision of a post."
      - id: distinct_acting_users
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [active editors, unique users, distinct editors, contributing users]
        desc: "Count of distinct user IDs that performed post history actions. Null user IDs are excluded."
      - id: content_edit_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (4, 5, 6, 24) THEN Id END)"
        synonyms: [edit count, post edits, revision edits, content changes]
        desc: "Count of post-creation edits to title, body, or tags, plus suggested edits applied (type IDs 4, 5, 6, 24)."
      - id: body_edit_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 5 THEN Id END)"
        synonyms: [body edits, post body changes, text edits]
        desc: "Count of post body edits made after creation (type ID 5)."
      - id: title_edit_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 4 THEN Id END)"
        synonyms: [title edits, title changes, headline edits]
        desc: "Count of post title edits made after creation (type ID 4)."
      - id: tag_edit_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 6 THEN Id END)"
        synonyms: [tag changes, tag updates, tagging edits]
        desc: "Count of post tag edits made after creation (type ID 6)."
      - id: suggested_edit_approved_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 24 THEN Id END)"
        synonyms: [approved suggestions, accepted suggested edits, suggestion approvals]
        desc: "Count of suggested edits that were approved and applied to posts (type ID 24)."
      - id: rollback_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (7, 8, 9) THEN Id END)"
        synonyms: [reverts, rollbacks, restored versions]
        desc: "Count of rollbacks of post body, title, or tags to an earlier version (type IDs 7, 8, 9)."
      - id: close_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 10 THEN Id END)"
        synonyms: [closures, posts closed, moderator closes]
        desc: "Count of posts closed by moderators (type ID 10)."
      - id: reopen_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 11 THEN Id END)"
        synonyms: [reopenings, posts reopened]
        desc: "Count of posts reopened after closure (type ID 11)."
      - id: deletion_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 12 THEN Id END)"
        synonyms: [posts deleted, delete actions]
        desc: "Count of post deletions (type ID 12)."
      - id: undeletion_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 13 THEN Id END)"
        synonyms: [posts restored, undelete actions]
        desc: "Count of post undeletions (type ID 13)."
      - id: moderation_action_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (10, 11, 12, 13, 14, 15, 19) THEN Id END)"
        synonyms: [moderation workload, moderator actions, mod events, moderation volume]
        desc: "Count of moderation actions: close, reopen, delete, undelete, lock, unlock, and question protection (type IDs 10, 11, 12, 13, 14, 15, 19)."
      - id: lock_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 14 THEN Id END)"
        synonyms: [posts locked, edit locks]
        desc: "Count of posts locked against edits (type ID 14)."
      - id: community_owned_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 16 THEN Id END)"
        synonyms: [community wiki events, wiki conversions]
        desc: "Count of posts marked as community owned (type ID 16)."
      - id: twitter_share_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId = 25 THEN Id END)"
        synonyms: [tweets, social shares, Twitter shares]
        desc: "Count of posts shared on Twitter (type ID 25)."
      - id: bounty_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (33, 34) THEN Id END)"
        synonyms: [bounty activity, bounty starts and closes]
        desc: "Count of bounties started on questions or closed (type IDs 33, 34)."
      - id: migration_events
        expr: "COUNT(CASE WHEN PostHistoryTypeId IN (35, 36) THEN Id END)"
        synonyms: [site migrations, posts moved, cross-site migrations]
        desc: "Count of posts migrated in from or away to another site (type IDs 35, 36)."
      - id: events_with_comment
        expr: "COUNT(CASE WHEN NOT Comment IS NULL AND LTRIM(RTRIM(Comment)) <> '' THEN Id END)"
        synonyms: [commented edits, explained changes, events with reason]
        desc: "Count of history events that include a non-blank free-text comment explaining the change."
      - id: comment_rate
        expr: "COUNT(CASE WHEN NOT Comment IS NULL AND LTRIM(RTRIM(Comment)) <> '' THEN Id END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [percent with comment, comment coverage, explanation rate]
        desc: "Share of history events that include a non-blank comment."
      - id: events_with_display_name
        expr: "COUNT(CASE WHEN NOT UserDisplayName IS NULL AND LTRIM(RTRIM(UserDisplayName)) <> '' THEN Id END)"
        synonyms: [named user events, events with username]
        desc: "Count of history events where the acting user has a non-blank public display name."
      - id: avg_revisions_per_post
        expr: "CAST(COUNT(*) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [revision intensity, edits per post, average revisions per post]
        desc: "Average number of post history events per distinct revised post."
      - id: avg_events_per_user
        expr: "CAST(COUNT(*) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [activity per editor, events per contributor]
        desc: "Average number of post history events per distinct acting user."
      - id: avg_text_length
        expr: "AVG(CAST(LENGTH(CAST(Text AS TEXT)) AS REAL(18, 2)))"
        synonyms: [average post length, mean body length, average content size]
        desc: "Average character length of the post text stored at each history event. Empty text is excluded."
  - table_name: postLinks
    name: "Community Post Relationship Links"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - CreationDate (nvarchar) · link creation timestamp text
        observed: 11,102 rows, 0% empty, 9,450 distinct, range 2010-07-21 14:47:33.0 .. 2014-09-13 20:54:31.0, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text; cast to datetime before date filtering, ordering, or arithmetic.
      - Id (bigint) · post link record identifier
        observed: 11,102 rows, 0% empty, 11,102 distinct, range 108 .. 3356789
      - LinkTypeId (bigint) · link relationship type code
        observed: 11,102 rows, 0% empty, 2 distinct, range 1 .. 3
        values: '1' (10,186) = Related link between two posts, not a duplicate; '3' (916) = Duplicate link marking one question as a duplicate
        rule: Only values 1 and 3 observed: 1 = related link, 3 = duplicate link. Filter on these codes.
      - PostId (bigint) · source post identifier
        observed: 11,102 rows, 0% empty, 7,604 distinct, range 4 .. 115360
        points to: many rows here → one posts row (join posts.Id)
      - RelatedPostId (bigint) · linked target post identifier
        observed: 11,102 rows, 0% empty, 5,177 distinct, range 1 .. 115163
        points to: many rows here → one posts row (join posts.Id)
    joins:
      - target_table: posts
        condition: "LEFT JOIN posts ON postLinks.PostId = posts.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON postLinks.RelatedPostId = posts.Id"
        cardinality: many_to_one
    measures:
      - id: total_post_links
        expr: "COUNT(*)"
        synonyms: [link count, total links, number of post links, post link volume]
        desc: "Count of all post link records in the table, covering both related and duplicate links."
      - id: related_link_count
        expr: "SUM(CASE WHEN LinkTypeId = 1 THEN 1 ELSE 0 END)"
        synonyms: [related links, related post links, non-duplicate links]
        desc: "Count of links with LinkTypeId 1, meaning a related link between two posts that is not a duplicate."
      - id: duplicate_link_count
        expr: "SUM(CASE WHEN LinkTypeId = 3 THEN 1 ELSE 0 END)"
        synonyms: [duplicate links, duplicate question links, duplicate markers]
        desc: "Count of links with LinkTypeId 3, where one question is marked as a duplicate of another."
      - id: duplicate_link_rate
        expr: "CAST(SUM(CASE WHEN LinkTypeId = 3 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [duplicate share, duplicate percentage, duplicate content rate, share of duplicate links]
        desc: "Share of all post links that are duplicate links (LinkTypeId 3)."
      - id: related_link_rate
        expr: "CAST(SUM(CASE WHEN LinkTypeId = 1 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [related share, related link percentage, related content rate]
        desc: "Share of all post links that are related links (LinkTypeId 1) rather than duplicates."
      - id: distinct_source_posts
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with links, linking posts, source post count, unique linking posts]
        desc: "Count of unique posts (PostId) that contain at least one outgoing link."
      - id: distinct_related_posts
        expr: "COUNT(DISTINCT RelatedPostId)"
        synonyms: [linked target posts, unique related posts, target post count]
        desc: "Count of unique posts (RelatedPostId) that are targets of at least one link."
      - id: avg_links_per_source_post
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [links per post, average link density, mean links per linking post]
        desc: "Average number of links created per post that contains at least one link."
      - id: duplicate_source_post_count
        expr: "COUNT(DISTINCT CASE WHEN LinkTypeId = 3 THEN PostId END)"
        synonyms: [posts marked as duplicate, duplicate questions, redundant posts]
        desc: "Count of unique posts that have been flagged as duplicates of another post (LinkTypeId 3, PostId side)."
      - id: canonical_target_post_count
        expr: "COUNT(DISTINCT CASE WHEN LinkTypeId = 3 THEN RelatedPostId END)"
        synonyms: [original posts, duplicate targets, canonical questions]
        desc: "Count of unique posts that other posts have been marked as duplicates of (LinkTypeId 3, RelatedPostId side)."
  - table_name: posts
    name: "Community Forum Posts Activity"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - AcceptedAnswerId (bigint) · accepted answer identifier
        observed: 91,966 rows, 84% empty, 14,697 distinct, range 5 .. 115345
        rule: Empty for 84% of rows; appears to be set only on questions with an accepted answer.
      - AnswerCount (bigint) · number of answers submitted
        observed: 91,966 rows, 53.3% empty, 31 distinct, range 0 .. 136
        rule: Empty for 53.3% of rows, matching the Title, Tags, and ViewCount gaps; appears to apply to questions only.
      - Body (nvarchar) · full post text content
        observed: 91,966 rows, 0.2% empty, 91,732 distinct, range 

<p>If I have understood correctly, then the problem is to ... .. Xorshift is a class of simple, extremely fast random number ...
        rule: May contain personal information; limit exposure of this column in outputs.
      - ClosedDate (nvarchar) · date post was closed
        observed: 91,966 rows, 98.2% empty, 1,610 distinct, range 2010-07-19 20:19:46.0 .. 2014-09-13 19:29:33.0, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text; empty appears to mean the post was never closed. Cast before date comparisons.
      - CommentCount (bigint) · number of comments
        observed: 91,966 rows, 0% empty, 39 distinct, range 0 .. 45
      - CommunityOwnedDate (nvarchar) · date became community-owned
        observed: 91,966 rows, 97.3% empty, 1,938 distinct, range 2010-07-19 19:13:28.0 .. 2014-09-11 14:06:19.0, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text; empty appears to mean the post is not community-owned. Cast before date comparisons.
      - CreaionDate (nvarchar) · original creation date
        observed: 91,966 rows, 0% empty, 91,255 distinct, range 2009-02-02 14:21:12.0 .. 2014-09-14 02:09:23.0, format YYYY-MM-DD hh:mm:ss
        rule: Column name is misspelled as CreaionDate; stored as text, so cast before date comparisons.
      - FavoriteCount (bigint) · times favorited by users
        observed: 91,966 rows, 85.6% empty, 77 distinct, range 0 .. 233
        rule: Empty for 85.6% of rows; likely means zero favorites, so coalesce nulls to 0 before summing.
      - Id (bigint) · unique post identifier
        observed: 91,966 rows, 0% empty, 91,966 distinct, range 1 .. 115378
        points to: many rows here → one votes row (join votes.PostId); many rows here → one comments row (join comments.PostId); many rows here → one postHistory row (join postHistory.PostId); many rows here → one postLinks row (join postLinks.PostId); many rows here → one postLinks row (join postLinks.RelatedPostId); many rows here → one tags row (join tags.WikiPostId); many rows here → one tags row (join tags.ExcerptPostId)
      - LasActivityDate (nvarchar) · most recent activity date
        observed: 91,966 rows, 0% empty, 72,647 distinct, range 2009-02-02 14:24:31.0 .. 2014-09-14 02:54:13.0, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text; cast before date comparisons or range filters.
      - LastEditDate (nvarchar) · date of last edit
        observed: 91,966 rows, 51% empty, 44,925 distinct, range 2010-07-19 19:21:15.0 .. 2014-09-14 02:54:13.0, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text; empty appears to mean the post was never edited. Cast before date comparisons.
      - LastEditorDisplayName (nvarchar) · last editor's display name
        observed: 91,966 rows, 99.5% empty, 59 distinct
        rule: Empty for 99.5% of rows, so it covers very few posts; check coverage before analysis.
      - LastEditorUserId (bigint) · last editor's user identifier
        observed: 91,966 rows, 51.5% empty, 6,578 distinct, range -1 .. 55733
        rule: Empty for 51.5% of rows, appears to mean no recorded edit.
        points to: many rows here → one users row (join users.Id)
      - OwnerDisplayName (nvarchar) · owner's display name
        observed: 91,966 rows, 97.3% empty, 1,603 distinct
        rule: Empty for 97.3% of rows; join on OwnerUserId for ownership analysis.
      - OwnerUserId (bigint) · owner's user identifier
        observed: 91,966 rows, 1.5% empty, 21,979 distinct, range -1 .. 55746
        points to: many rows here → one users row (join users.Id)
      - ParentId (bigint) · parent post identifier
        observed: 91,966 rows, 48.1% empty, 29,006 distinct, range 1 .. 115375
        rule: Empty for 48.1% of rows; appears to be empty for questions, which have no parent post.
      - PostTypeId (bigint) · post category code
        observed: 91,966 rows, 0% empty, 7 distinct, range 1 .. 7
        values: '2' (47,755) = Answer contributed to a question; '1' (42,912) = Question posted by a community member; '5' (640) = Tag wiki, the full description for a tag; '4' (639) = Tag wiki excerpt, a short tag description; '6' (9) = Moderator nomination post; '3' (6) = Orphaned tag wiki no longer attached to a tag; '7' (5) = Wiki placeholder for a not-yet-written wiki
        rule: 1 = question, 2 = answer; codes 3 to 7 are tag wiki and other special post types.
      - Score (bigint) · net community vote score
        observed: 91,966 rows, 0% empty, 130 distinct, range -19 .. 192
        rule: Can be negative; it is upvotes minus downvotes, not a count of either.
      - Tags (nvarchar) · topic labels for post
        observed: 91,966 rows, 53.3% empty, 28,528 distinct, range <absolute-risk> .. <z-test>
        rule: Empty for 53.3% of rows; appears to be populated only for questions.
      - Title (nvarchar) · post headline text
        observed: 91,966 rows, 53.3% empty, 42,869 distinct, range   How to perform pooled cross-sectional time series analysis... .. ΓÇ£The statistician should set the probability of Type I err...
        rule: Empty for 53.3% of rows; appears to be populated only for questions.
      - ViewCount (bigint) · total post views
        observed: 91,966 rows, 53.3% empty, 3,714 distinct, range 1 .. 175495
        rule: Empty for 53.3% of rows; appears to apply to questions only, so null is not zero.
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
    measures:
      - id: FavoriteCount
        expr: "SUM(FavoriteCount)"
        synonyms: [number of favorites, bookmark count, saves]
        desc: "The total number of times users have marked the post as a favorite."
      - id: CommentCount
        expr: "SUM(CommentCount)"
        synonyms: [number of comments, comment total, discussion count]
        desc: "The total number of comments posted on the post."
      - id: AnswerCount
        expr: "SUM(AnswerCount)"
        synonyms: [number of answers, answer total, responses count]
        desc: "The total number of answers submitted to the question post."
      - id: ViewCount
        expr: "SUM(ViewCount)"
        synonyms: [number of views, page views, impressions]
        desc: "The total number of times the post has been viewed."
      - id: Score
        expr: "SUM(Score)"
        synonyms: [vote score, net votes, rating]
        desc: "The net community vote score of the post, calculated from upvotes minus downvotes."
      - id: total_posts
        expr: "COUNT(Id)"
        synonyms: [post count, number of posts, content volume]
        desc: "Count of all posts across every post type."
      - id: question_count
        expr: "COUNT(CASE WHEN PostTypeId = 1 THEN Id END)"
        synonyms: [questions asked, number of questions]
        desc: "Count of posts whose PostTypeId is 1 (Question posted by a community member)."
      - id: answer_post_count
        expr: "COUNT(CASE WHEN PostTypeId = 2 THEN Id END)"
        synonyms: [answers submitted, number of answers posted]
        desc: "Count of posts whose PostTypeId is 2 (Answer contributed to a question)."
      - id: total_views
        expr: "SUM(ViewCount)"
        synonyms: [views, page views, total post views]
        desc: "Sum of view counts across all posts."
      - id: avg_views_per_post
        expr: "AVG(CAST(ViewCount AS REAL))"
        synonyms: [average views, mean views, views per post]
        desc: "Mean view count per post, ignoring posts with no recorded view count."
      - id: total_score
        expr: "SUM(Score)"
        synonyms: [net votes, vote total, community score total]
        desc: "Sum of net community vote scores (upvotes minus downvotes) across posts."
      - id: avg_score_per_post
        expr: "AVG(CAST(Score AS REAL))"
        synonyms: [average score, mean vote score, average rating]
        desc: "Mean net vote score per post."
      - id: total_favorites
        expr: "SUM(FavoriteCount)"
        synonyms: [favorite count, bookmarks total, favorites]
        desc: "Sum of times users marked posts as favorites."
      - id: favorites_per_1000_views
        expr: "1000.0 * SUM(FavoriteCount) / NULLIF(SUM(ViewCount), 0)"
        synonyms: [favorite rate, favorite conversion, favorites per thousand views]
        desc: "Favorites normalised per 1,000 views; shows how strongly viewed content converts to favorites."
      - id: total_comments
        expr: "SUM(CommentCount)"
        synonyms: [comment volume, number of comments]
        desc: "Sum of comments posted on all posts."
      - id: avg_comments_per_post
        expr: "AVG(CAST(CommentCount AS REAL))"
        synonyms: [comments per post, comment intensity]
        desc: "Mean number of comments per post."
      - id: avg_answers_per_question
        expr: "AVG(CASE WHEN PostTypeId = 1 THEN CAST(AnswerCount AS REAL) END)"
        synonyms: [answers per question, answer density, average answer count]
        desc: "Mean AnswerCount across question posts (PostTypeId 1), ignoring null answer counts."
      - id: accepted_answer_rate
        expr: "1.0 * COUNT(CASE WHEN PostTypeId = 1 AND NOT AcceptedAnswerId IS NULL THEN Id END) / NULLIF(COUNT(CASE WHEN PostTypeId = 1 THEN Id END), 0)"
        synonyms: [acceptance rate, questions with accepted answer ratio, resolution rate]
        desc: "Share of question posts that have an accepted answer."
      - id: closed_post_count
        expr: "COUNT(ClosedDate)"
        synonyms: [closed questions, locked posts]
        desc: "Count of posts that have a ClosedDate, meaning they were closed to new answers."
      - id: community_owned_post_count
        expr: "COUNT(CommunityOwnedDate)"
        synonyms: [wiki posts, community wiki count]
        desc: "Count of posts that became community-owned (have a CommunityOwnedDate)."
      - id: edited_post_count
        expr: "COUNT(LastEditDate)"
        synonyms: [posts edited, revised posts]
        desc: "Count of posts that have been edited at least once (have a LastEditDate)."
      - id: unique_owners
        expr: "COUNT(DISTINCT OwnerUserId)"
        synonyms: [active authors, contributing users, distinct contributors]
        desc: "Distinct count of users who created or own at least one post."
      - id: unique_editors
        expr: "COUNT(DISTINCT LastEditorUserId)"
        synonyms: [active editors, distinct editors]
        desc: "Distinct count of users who made the most recent edit on at least one post."
  - table_name: tags
    name: "Community Discussion Topic Tags"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Count (bigint) · number of tagged posts
        observed: 1,032 rows, 0% empty, 272 distinct, range 1 .. 7244
        rule: Counts posts carrying this tag; higher = more posts. Minimum observed is 1, so no zero values.
      - ExcerptPostId (bigint) · tag excerpt post identifier
        observed: 1,032 rows, 42.2% empty, 596 distinct, range 2331 .. 114058
        rule: Empty for about 42% of rows; these tags have no excerpt post. Appears to pair with WikiPostId, which has the same empty share.
        points to: many rows here → one posts row (join posts.Id)
      - Id (bigint) · unique tag record identifier
        observed: 1,032 rows, 0% empty, 1,032 distinct, range 1 .. 1869
      - TagName (nvarchar) · tag text label
        observed: 1,032 rows, 0% empty, 1,032 distinct, range 2sls .. z-test
      - WikiPostId (bigint) · tag wiki post identifier
        observed: 1,032 rows, 42.2% empty, 596 distinct, range 2254 .. 114057
        rule: Empty for about 42% of rows; these tags have no wiki post. Appears to pair with ExcerptPostId, which has the same empty share.
        points to: many rows here → one posts row (join posts.Id)
    joins:
      - target_table: posts
        condition: "LEFT JOIN posts ON tags.WikiPostId = posts.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON tags.ExcerptPostId = posts.Id"
        cardinality: many_to_one
    measures:
      - id: Count
        expr: "SUM(Count)"
        synonyms: [post count, tag usage count, number of tagged posts]
        desc: "The number of posts that have been tagged with this tag."
      - id: total_tagged_posts
        expr: "SUM(\"Count\")"
        synonyms: [total tag applications, total post-tag count, tagged post volume, sum of tag counts]
        desc: "Sum of the number of posts attached to all tags. A post carrying several tags is counted once per tag."
      - id: avg_posts_per_tag
        expr: "AVG(\"Count\")"
        synonyms: [mean posts per tag, average tag usage, avg tag count]
        desc: "Average number of posts tagged with each tag."
      - id: max_posts_per_tag
        expr: "MAX(\"Count\")"
        synonyms: [peak tag usage, most used tag count, top tag post count]
        desc: "Highest number of posts attached to any single tag."
      - id: tag_count
        expr: "COUNT(Id)"
        synonyms: [number of tags, distinct tag records, tag total]
        desc: "Number of tag records in the table."
      - id: distinct_wiki_posts
        expr: "COUNT(DISTINCT WikiPostId)"
        synonyms: [unique tag wiki posts, wiki post count, tag wiki coverage]
        desc: "Number of unique wiki posts linked to tags."
      - id: distinct_excerpt_posts
        expr: "COUNT(DISTINCT ExcerptPostId)"
        synonyms: [unique tag excerpts, excerpt post count, tag excerpt coverage]
        desc: "Number of unique excerpt posts linked to tags."
      - id: tags_missing_wiki_post
        expr: "SUM(CASE WHEN WikiPostId IS NULL THEN 1 ELSE 0 END)"
        synonyms: [tags without wiki, wiki gaps, untagged wiki count]
        desc: "Number of tags that have no linked wiki post."
      - id: share_tags_missing_wiki_post
        expr: "AVG(CASE WHEN WikiPostId IS NULL THEN 1.0 ELSE 0.0 END)"
        synonyms: [wiki gap rate, percent tags without wiki, missing wiki ratio]
        desc: "Proportion of tags that have no linked wiki post, expressed as a fraction between 0 and 1."
      - id: tags_missing_excerpt_post
        expr: "SUM(CASE WHEN ExcerptPostId IS NULL THEN 1 ELSE 0 END)"
        synonyms: [tags without excerpt, excerpt gaps, missing summary count]
        desc: "Number of tags that have no linked excerpt post."
  - table_name: users
    name: "Developer Community Member Accounts"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - AboutMe (nvarchar) · self-written profile biography text
        observed: 40,325 rows, 76.7% empty, 9,094 distinct
        rule: 76.7% empty; blank means the user wrote no biography.
      - AccountId (bigint) · linked platform account identifier
        observed: 40,325 rows, 0% empty, 40,325 distinct, range -1 .. 5027354
        rule: Value -1 appears to be a placeholder rather than a real account link.
      - Age (bigint) · self-reported age in years [unit: years]
        observed: 40,325 rows, 79.4% empty, 70 distinct, unit years
        rule: 79.4% empty; blanks mean age not provided, so do not treat them as zero.
      - CreationDate (nvarchar) · account creation timestamp
        observed: 40,325 rows, 0% empty, 40,315 distinct, range 2010-07-19 06:55:26.0 .. 2014-09-14 01:01:44.0, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text in YYYY-MM-DD hh:mm:ss format; earlier date means older account.
      - DisplayName (nvarchar) · public display name
        observed: 40,325 rows, 0% empty, 34,875 distinct
        rule: Not unique: 34,875 distinct names across 40,325 rows, so do not use as a key.
      - DownVotes (bigint) · downvotes cast by user
        observed: 40,325 rows, 0% empty, 76 distinct, range 0 .. 1920
        rule: 0 means no downvotes cast, not missing.
      - Id (bigint) · unique user record identifier
        observed: 40,325 rows, 0% empty, 40,325 distinct, range -1 .. 55747
        rule: Contains -1 and is unique per row, so usable as a key.
        points to: many rows here → one votes row (join votes.UserId); many rows here → one comments row (join comments.UserId); many rows here → one badges row (join badges.UserId); many rows here → one postHistory row (join postHistory.UserId); many rows here → one posts row (join posts.OwnerUserId); many rows here → one posts row (join posts.LastEditorUserId)
      - LastAccessDate (nvarchar) · last platform access timestamp
        observed: 40,325 rows, 0% empty, 40,287 distinct, range 2010-07-19 06:55:26.0 .. 2014-09-14 03:05:57.0, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text in YYYY-MM-DD hh:mm:ss format; later value means more recent access.
      - Location (nvarchar) · user-entered profile location
        observed: 40,325 rows, 71% empty, 2,421 distinct
        rule: Free text at mixed granularity (city, region, or country); 71% empty.
      - ProfileImageUrl (nvarchar) · profile picture web address
        observed: 40,325 rows, 59.1% empty, 13,115 distinct
        rule: Empty value means the user has no profile picture set.
      - Reputation (bigint) · community standing score
        observed: 40,325 rows, 0% empty, 965 distinct, range 1 .. 87393
        rule: Higher score means greater standing; observed minimum is 1.
      - UpVotes (bigint) · upvotes cast by user
        observed: 40,325 rows, 0% empty, 332 distinct, range 0 .. 11442
        rule: 0 means no upvotes cast, not missing.
      - Views (bigint) · times profile viewed by others
        observed: 40,325 rows, 0% empty, 362 distinct, range 0 .. 20932
        rule: 0 means the profile has never been viewed, not missing.
      - WebsiteUrl (nvarchar) · linked personal website address
        observed: 40,325 rows, 79.9% empty, 7,780 distinct
        rule: 79.9% empty; blank means no website was linked.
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
        desc: "The number of times the user's profile has been viewed by others."
      - id: Reputation
        expr: "SUM(Reputation)"
        synonyms: [user score, community points, standing]
        desc: "The numeric score representing the user's standing in the community based on their contributions and activity."
      - id: total_members
        expr: "COUNT(Id)"
        synonyms: [member count, registered users, total accounts]
        desc: "Count of registered member records in the users table."
      - id: active_members_30d
        expr: "COUNT(CASE WHEN STR_TO_TIME(LastAccessDate, '%Y-%m-%d %H:%M:%S') >= DATE('2014-09-14 03:05:57', '-30 DAY') THEN Id END)"
        synonyms: [monthly active users, active member count, recently active members]
        desc: "Count of members whose LastAccessDate falls within the 30 days ending on the latest observed LastAccessDate (2014-09-14 03:05:57). The window end is anchored to the observed data maximum, not the curr..."
      - id: engagement_rate
        expr: "COUNT(CASE WHEN STR_TO_TIME(LastAccessDate, '%Y-%m-%d %H:%M:%S') >= DATE('2014-09-14 03:05:57', '-30 DAY') THEN Id END) * 1.0 / NULLIF(COUNT(Id), 0)"
        synonyms: [active member rate, activity rate, community engagement percentage]
        desc: "Share of registered members who accessed the platform within the 30-day window ending on the latest observed LastAccessDate."
      - id: total_reputation
        expr: "SUM(Reputation)"
        synonyms: [reputation points total, sum of reputation, community reputation score]
        desc: "Sum of reputation scores across all members."
      - id: average_reputation
        expr: "AVG(CAST(Reputation AS REAL))"
        synonyms: [mean reputation, avg reputation per member, typical reputation]
        desc: "Mean reputation score per member."
      - id: max_reputation
        expr: "MAX(Reputation)"
        synonyms: [top reputation, peak reputation, highest member reputation]
        desc: "Highest reputation score held by any member."
      - id: total_upvotes_cast
        expr: "SUM(UpVotes)"
        synonyms: [upvotes given, total upvotes, positive votes cast]
        desc: "Sum of upvotes cast by members on posts."
      - id: total_downvotes_cast
        expr: "SUM(DownVotes)"
        synonyms: [downvotes given, total downvotes, negative votes cast]
        desc: "Sum of downvotes cast by members on posts."
      - id: upvote_share
        expr: "SUM(UpVotes) * 1.0 / NULLIF(SUM(UpVotes) + SUM(DownVotes), 0)"
        synonyms: [upvote ratio, positive vote share, approval rate of votes]
        desc: "Proportion of all cast votes that are upvotes, calculated as total upvotes divided by total upvotes plus total downvotes."
      - id: total_profile_views
        expr: "SUM(Views)"
        synonyms: [profile visits, total views, profile impressions]
        desc: "Sum of times member profiles have been viewed by others."
      - id: average_profile_views
        expr: "AVG(CAST(Views AS REAL))"
        synonyms: [avg profile views, mean profile visits, views per member]
        desc: "Mean number of profile views per member."
      - id: profile_completion_rate_about_me
        expr: "COUNT(CASE WHEN NOT NULLIF(LTRIM(RTRIM(AboutMe)), '') IS NULL THEN Id END) * 1.0 / NULLIF(COUNT(Id), 0)"
        synonyms: [bio completion rate, profile bio rate, members with biography share]
        desc: "Share of members who have written a non-blank About Me biography."
      - id: average_account_span_days
        expr: "AVG(CAST(CAST((JULIANDAY(STR_TO_TIME(LastAccessDate, '%Y-%m-%d %H:%M:%S')) - JULIANDAY(STR_TO_TIME(CreationDate, '%Y-%m-%d %H:%M:%S'))) AS INTEGER) AS REAL))"
        synonyms: [average membership lifespan, avg days since sign-up at last visit, member tenure days]
        desc: "Mean number of days between account creation and the member's last recorded platform access."
  - table_name: votes
    name: "Community Content Voting Activity"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - BountyAmount (bigint) · reputation bounty offered on post
        observed: 38,930 rows, 99.7% empty, 6 distinct, range 0 .. 200
        values: '50' (53) = Bounty of 50 reputation points offered; '100' (30) = Bounty of 100 reputation points offered; '25' (12) = Bounty of 25 reputation points offered; '150' (3) = Bounty of 150 reputation points offered; '0' (2) = No reputation bounty offered; '200' (1) = Bounty of 200 reputation points offered
        rule: Mostly empty; 0 explicitly means no reputation bounty was offered.
      - CreationDate (nvarchar) · vote date as text
        observed: 38,930 rows, 0% empty, 287 distinct, range 2010-07-19 .. 2011-05-01, format YYYY-MM-DD
        rule: Stored as text in YYYY-MM-DD format; cast to date before date arithmetic.
      - Id (bigint) · vote record identifier
        observed: 38,930 rows, 0% empty, 38,930 distinct, range 1 .. 43538
      - PostId (bigint) · voted post identifier
        observed: 38,930 rows, 0% empty, 8,584 distinct, range 1 .. 16921
        rule: Repeats across votes; count distinct PostId to get unique posts.
        points to: many rows here → one posts row (join posts.Id)
      - UserId (bigint) · voter user identifier
        observed: 38,930 rows, 91.2% empty, 509 distinct, range 5 .. 11954
        rule: 91.2% empty; exclude nulls before counting distinct voters.
        points to: many rows here → one users row (join users.Id)
      - VoteTypeId (bigint) · vote type code
        observed: 38,930 rows, 0% empty, 10 distinct, range 1 .. 16
        values: '2' (33,323) = Upvote on a post; '5' (3,365) = Favorited post by a user; '1' (1,451) = Accepted answer by original asker; '3' (444) = Downvote on a post; '16' (111) = Approval of suggested post edit; '15' (72) = Moderator review or moderation action; '8' (60) = Bounty started on a post; '9' (59) = Bounty closed, awarded to answer; '11' (44) = Post undeleted by moderator; '10' (1) = Post deleted by moderator
        rule: Categorical code, not a scale; many codes are non-vote actions such as bounties, favorites, or moderation.
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON votes.UserId = users.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON votes.PostId = posts.Id"
        cardinality: many_to_one
    measures:
      - id: BountyAmount
        expr: "SUM(BountyAmount)"
        synonyms: [bounty value, reward amount, bounty points]
        desc: "The reward amount, in reputation points, offered on a post to attract answers or votes."
      - id: total_votes
        expr: "COUNT(Id)"
        synonyms: [vote count, total vote records, voting activity]
        desc: "Count of all vote records cast across the platform."
      - id: distinct_voters
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique voters, active voters, voting users]
        desc: "Count of unique users who cast at least one attributed vote. Votes with no UserId are excluded."
      - id: distinct_posts_voted
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [unique posts voted on, posts with votes, voted posts]
        desc: "Count of unique posts that received at least one vote."
      - id: votes_per_voter
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [average votes per user, votes per active voter, voter intensity]
        desc: "Average number of attributed vote records per distinct voter. Uses total votes divided by distinct UserId count, so unattributed votes inflate the numerator only."
      - id: votes_per_post
        expr: "COUNT(Id) * 1.0 / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [average votes per post, post vote density, votes per voted post]
        desc: "Average number of vote records per distinct post that received votes."
      - id: upvote_count
        expr: "SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END)"
        synonyms: [upvotes, endorsements, positive votes]
        desc: "Count of votes with VoteTypeId 2, which represent upvotes on a post."
      - id: downvote_count
        expr: "SUM(CASE WHEN VoteTypeId = 3 THEN 1 ELSE 0 END)"
        synonyms: [downvotes, negative votes, rejections]
        desc: "Count of votes with VoteTypeId 3, which represent downvotes on a post."
      - id: net_votes
        expr: "SUM(CASE WHEN VoteTypeId = 2 THEN 1 WHEN VoteTypeId = 3 THEN -1 ELSE 0 END)"
        synonyms: [net score, vote balance, approval balance]
        desc: "Upvotes minus downvotes, a simple community approval balance for posts."
      - id: upvote_share_pct
        expr: "100.0 * SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END) / NULLIF(SUM(CASE WHEN VoteTypeId IN (2, 3) THEN 1 ELSE 0 END), 0)"
        synonyms: [approval rate, upvote ratio, positive vote percentage]
        desc: "Percentage of up and down votes that are upvotes. Excludes favorites, accepted answers, bounties and moderation records."
      - id: favorite_count
        expr: "SUM(CASE WHEN VoteTypeId = 5 THEN 1 ELSE 0 END)"
        synonyms: [favorites, bookmarks, saved posts]
        desc: "Count of votes with VoteTypeId 5, which represent a user favoriting a post."
      - id: accepted_answer_count
        expr: "SUM(CASE WHEN VoteTypeId = 1 THEN 1 ELSE 0 END)"
        synonyms: [accepted answers, answer acceptances, solved answers]
        desc: "Count of votes with VoteTypeId 1, which represent answers accepted by the original asker."
      - id: bounty_started_count
        expr: "SUM(CASE WHEN VoteTypeId = 8 THEN 1 ELSE 0 END)"
        synonyms: [bounty starts, bounties offered, bounty count]
        desc: "Count of votes with VoteTypeId 8, which represent bounties started on a post."
      - id: bounty_closed_count
        expr: "SUM(CASE WHEN VoteTypeId = 9 THEN 1 ELSE 0 END)"
        synonyms: [bounties awarded, closed bounties, bounty awards]
        desc: "Count of votes with VoteTypeId 9, which represent bounties closed and awarded to an answer."
      - id: total_bounty_points
        expr: "SUM(BountyAmount)"
        synonyms: [bounty reputation, bounty value, reputation offered]
        desc: "Sum of reputation points offered as bounties across vote records."
      - id: average_bounty_amount
        expr: "AVG(CAST(BountyAmount AS REAL(18, 2)))"
        synonyms: [mean bounty, average reward, avg bounty points]
        desc: "Average reputation bounty per vote record, ignoring records where BountyAmount is null."
      - id: moderation_action_count
        expr: "SUM(CASE WHEN VoteTypeId IN (10, 11, 15) THEN 1 ELSE 0 END)"
        synonyms: [moderator actions, moderation events, mod activity]
        desc: "Count of moderation records: post deleted by moderator (10), post undeleted by moderator (11), and moderator review or moderation action (15)."
      - id: edit_approval_count
        expr: "SUM(CASE WHEN VoteTypeId = 16 THEN 1 ELSE 0 END)"
        synonyms: [approved edits, suggested edit approvals, edit acceptances]
        desc: "Count of votes with VoteTypeId 16, which represent approvals of suggested post edits."
