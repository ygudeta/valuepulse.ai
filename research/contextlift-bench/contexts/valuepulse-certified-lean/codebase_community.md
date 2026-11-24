semantic_models:
  - table_name: badges
    name: "Community Member Badge Awards"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Date (nvarchar): the date that the user obtained the badge (confirmed by a person)
        observed: 79,851 rows, 0% empty, 65,586 distinct, range 2010-07-19 19:39:07.0 .. 2014-09-14 02:31:28.0, format YYYY-MM-DD hh:mm:ss
      - Id (bigint): the badge id (confirmed by a person)
        observed: 79,851 rows, 0% empty, 79,851 distinct, range 1 .. 92240
      - Name (nvarchar): the badge name the user obtained (confirmed by a person)
        observed: 79,851 rows, 0% empty, 153 distinct
      - UserId (bigint): User Id; the unique id of the user (confirmed by a person)
        observed: 79,851 rows, 0% empty, 25,078 distinct
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON badges.UserId = users.Id"
        cardinality: many_to_one
    measures:
      - id: badge_count
        expr: "COUNT(Id)"
        synonyms: [badges awarded, total badges, award count, number of badges]
        desc: "Total number of badge award records."
      - id: distinct_badge_recipients
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique badge earners, users with badges, badge recipients, distinct earners]
        desc: "Number of unique users who have received at least one badge."
      - id: distinct_badge_types
        expr: "COUNT(DISTINCT Name)"
        synonyms: [unique badges, badge variety, number of badge names, distinct badge names]
        desc: "Number of unique badge names awarded."
      - id: average_badges_per_recipient
        expr: "CAST(COUNT(Id) AS REAL) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [badges per earner, average badges per user, badge depth, avg badges per recipient]
        desc: "Average number of badge awards per user who has earned at least one badge, calculated as total badge awards divided by distinct recipients."
      - id: distinct_award_timestamps
        expr: "COUNT(DISTINCT \"Date\")"
        synonyms: [unique award times, distinct award dates, distinct badge timestamps]
        desc: "Number of unique date-time values recorded for badge awards."
  - table_name: comments
    name: "Community Post Comments Engagement Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - CreationDate (nvarchar): Creation Date; the creation date of the comment (confirmed by a person)
        observed: 174,285 rows, 0% empty, 174,100 distinct, range 2009-02-02 14:45:19.0 .. 2014-09-14 02:04:27.0, format YYYY-MM-DD hh:mm:ss
      - Id (bigint): the comment Id (confirmed by a person)
        observed: 174,285 rows, 0% empty, 174,285 distinct, range 1 .. 221292
      - PostId (bigint): Post Id; the unique id of the post (confirmed by a person)
        observed: 174,285 rows, 0% empty, 53,416 distinct, range 1 .. 115376
      - Score (bigint): rating score. Values: commonsense evidence: The score is from 0 to 100. The score more than 60 refers that the comment is a positive comment. The score less than 60 refers that the comment is a negative comment. (confirmed by a person)
        observed: 174,285 rows, 0% empty, 36 distinct, range 0 .. 90
      - Text (nvarchar): the detailed content of the comment (confirmed by a person)
        observed: 174,285 rows, 0% empty, 173,566 distinct, range -----  Data ----- .. ΓÖª: Thank you!
      - UserDisplayName (nvarchar): User Display Name; user's display name (confirmed by a person)
        observed: 174,285 rows, 98.4% empty, 924 distinct
      - UserId (bigint): User Id; the id of the user who post the comment (confirmed by a person)
        observed: 174,285 rows, 1.6% empty, 13,647 distinct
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
        synonyms: [net votes, rating, vote total]
        desc: "The net community rating (upvotes minus downvotes) assigned to the record."
      - id: comment_count
        expr: "COUNT(Id)"
        synonyms: [number of comments, total comments, comment volume]
        desc: "Total number of comment records in the dataset."
      - id: distinct_commenters
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique commenters, active commenters, unique users commenting, participating users]
        desc: "Number of unique user IDs that wrote at least one comment, excluding records with no UserId."
      - id: distinct_posts_commented
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [discussed posts, unique posts commented on, active discussions]
        desc: "Number of unique posts that received at least one comment."
      - id: comments_per_post
        expr: "CAST(COUNT(Id) AS REAL) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [average comments per post, discussion depth, comment density]
        desc: "Average number of comments per post that has at least one comment."
      - id: comments_per_commenter
        expr: "CAST(COUNT(Id) AS REAL) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [average comments per user, commenter frequency, comments per active user]
        desc: "Average number of comments per distinct identified commenter."
      - id: total_score
        expr: "SUM(Score)"
        synonyms: [total rating, net votes, sum of votes]
        desc: "Sum of net community ratings (upvotes minus downvotes) across all comments."
      - id: average_score
        expr: "AVG(CAST(Score AS REAL))"
        synonyms: [mean score, average rating, average net votes]
        desc: "Mean net community rating per comment."
      - id: max_score
        expr: "MAX(Score)"
        synonyms: [top comment score, highest rating, peak score]
        desc: "Highest net community rating received by any single comment."
      - id: positively_scored_comments
        expr: "SUM(CASE WHEN Score > 0 THEN 1 ELSE 0 END)"
        synonyms: [well-received comments, upvoted comments, positive comments]
        desc: "Number of comments with a net community rating greater than zero."
      - id: positive_score_rate
        expr: "CAST(SUM(CASE WHEN Score > 0 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(Id), 0)"
        synonyms: [upvote rate, percent positively rated, approval rate]
        desc: "Share of comments with a net community rating greater than zero."
      - id: comments_without_user_id
        expr: "SUM(CASE WHEN UserId IS NULL THEN 1 ELSE 0 END)"
        synonyms: [unattributed comments, missing user comments, unknown author comments]
        desc: "Number of comments where the UserId is missing."
      - id: comments_without_user_id_rate
        expr: "CAST(SUM(CASE WHEN UserId IS NULL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(Id), 0)"
        synonyms: [unattributed comment rate, missing user share, unknown author rate]
        desc: "Share of all comments where the UserId is missing."
      - id: comments_with_display_name
        expr: "SUM(CASE WHEN NOT UserDisplayName IS NULL AND LTRIM(RTRIM(UserDisplayName)) <> '' THEN 1 ELSE 0 END)"
        synonyms: [named commenter comments, comments with username, visible author comments]
        desc: "Number of comments whose author has a non-blank public display name."
      - id: average_comment_length
        expr: "AVG(CAST(LENGTH(CAST(Text AS TEXT)) AS REAL))"
        synonyms: [average text length, mean comment size, average characters per comment]
        desc: "Average number of characters in the comment text."
      - id: latest_comment_timestamp
        expr: "MAX(STR_TO_TIME(CreationDate, '%Y-%m-%d %H:%M:%S'))"
        synonyms: [last comment date, most recent comment, latest activity]
        desc: "Most recent comment creation timestamp, parsed from the text CreationDate in YYYY-MM-DD hh:mm:ss format."
      - id: earliest_comment_timestamp
        expr: "MIN(STR_TO_TIME(CreationDate, '%Y-%m-%d %H:%M:%S'))"
        synonyms: [first comment date, oldest comment, earliest activity]
        desc: "Earliest comment creation timestamp, parsed from the text CreationDate in YYYY-MM-DD hh:mm:ss format."
  - table_name: postHistory
    name: "Community Post Change History"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Comment (nvarchar): comments of the post (confirmed by a person)
        observed: 303,155 rows, 59.8% empty, 42,792 distinct, range   .. Zoomed in on images
      - CreationDate (nvarchar): Creation Date; the creation date of the post (confirmed by a person)
        observed: 303,155 rows, 0% empty, 189,959 distinct, range 2009-02-02 14:21:12.0 .. 2014-09-14 02:54:13.0, format YYYY-MM-DD hh:mm:ss
      - Id (bigint): the post history id (confirmed by a person)
        observed: 303,155 rows, 0% empty, 303,155 distinct, range 1 .. 386848
      - PostHistoryTypeId (bigint): Post History Type Id; the id of the post history type (confirmed by a person)
        observed: 303,155 rows, 0% empty, 25 distinct, range 1 .. 38
        values: '2' (91,974) = Initial post body set at creation; '5' (69,413) = Post body edited; '3' (42,921) = Initial tags set at creation; '1' (42,909) = Initial post title set at creation; '4' (16,008) = Post title edited; '6' (12,731) = Post tags edited; '25' (10,320) = Post shared on Twitter; '24' (7,017) = Suggested edit applied; '16' (2,193) = Post marked community owned; '10' (1,798) = Post closed; '36' (1,476) = Post migrated in from another site; '33' (1,215) = Post notice added; '34' (1,043) = Post notice removed; '13' (470) = Post undeleted; '12' (467) = Post deleted; '38' (274); '14' (219) = Post locked; '11' (189) = Post reopened; '8' (174) = Body rolled back to earlier version; '37' (84); '35' (79) = Post migrated away to another site; '7' (49) = Title rolled back to earlier version; '15' (49) = Post unlocked; '19' (45) = Question merged with another post; '9' (38) = Tags rolled back to earlier version
      - PostId (bigint): Post Id; the unique id of the post (confirmed by a person)
        observed: 303,155 rows, 0% empty, 91,976 distinct, range 1 .. 115378
      - RevisionGUID (nvarchar): Revision GUID; the revision globally unique id of the post (confirmed by a person)
        observed: 303,155 rows, 0% empty, 193,951 distinct, range 00000000-0000-0000-0000-000000000000 .. ffffd732-af8d-4bbf-b781-27eac5afeedd
      - Text (nvarchar): the detailed content of the post (confirmed by a person)
        observed: 303,155 rows, 8.1% empty, 250,115 distinct, range                                                             ... .. ΓÇó	Since this is time series data you would be well advised...
      - UserDisplayName (nvarchar): User Display Name; user's display name (confirmed by a person)
        observed: 303,155 rows, 98.4% empty, 1,153 distinct
      - UserId (bigint): User Id; the user who post the post (confirmed by a person)
        observed: 303,155 rows, 7% empty, 22,107 distinct, range -1 .. 55746
    joins:
      - target_table: users
        condition: "LEFT JOIN users ON postHistory.UserId = users.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON postHistory.PostId = posts.Id"
        cardinality: many_to_one
    measures:
      - id: total_history_events
        expr: "COUNT(Id)"
        synonyms: [total revisions, history event count, audit events]
        desc: "Count of all post history records."
      - id: distinct_posts_with_history
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts revised, unique posts with edits, posts with history]
        desc: "Number of unique posts that have at least one history event."
      - id: distinct_revisions
        expr: "COUNT(DISTINCT RevisionGUID)"
        synonyms: [revision count, unique revisions, revision groups]
        desc: "Number of unique RevisionGUID values, each grouping related changes made in a single revision."
      - id: distinct_identified_editors
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [active editors, unique contributors, distinct users]
        desc: "Number of unique users (UserId) who performed at least one history event."
      - id: avg_events_per_post
        expr: "CAST(COUNT(Id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [events per post, average revisions per post, history depth]
        desc: "Average number of history events per distinct post."
      - id: initial_creation_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (1, 2, 3) THEN 1 ELSE 0 END)"
        synonyms: [creation events, original post events, initial set events]
        desc: "Count of events where the initial title, body, or tags were set at creation (type IDs 1, 2, 3)."
      - id: title_edit_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 4 THEN 1 ELSE 0 END)"
        synonyms: [title edits, title revisions]
        desc: "Count of post title edits (type ID 4)."
      - id: body_edit_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 5 THEN 1 ELSE 0 END)"
        synonyms: [body edits, content edits, body revisions]
        desc: "Count of post body edits (type ID 5)."
      - id: tag_edit_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 6 THEN 1 ELSE 0 END)"
        synonyms: [tag edits, tag revisions, tag changes]
        desc: "Count of post tag edits (type ID 6)."
      - id: rollback_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (7, 8, 9) THEN 1 ELSE 0 END)"
        synonyms: [reverts, version rollbacks, restored versions]
        desc: "Count of rollbacks to an earlier version of the title, body, or tags (type IDs 7, 8, 9)."
      - id: suggested_edits_applied
        expr: "SUM(CASE WHEN PostHistoryTypeId = 24 THEN 1 ELSE 0 END)"
        synonyms: [applied suggestions, accepted suggested edits]
        desc: "Count of suggested edits that were applied to a post (type ID 24)."
      - id: closure_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 10 THEN 1 ELSE 0 END)"
        synonyms: [post closures, closed posts, close actions]
        desc: "Count of posts closed (type ID 10)."
      - id: reopen_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 11 THEN 1 ELSE 0 END)"
        synonyms: [reopenings, reopened posts]
        desc: "Count of posts reopened (type ID 11)."
      - id: deletion_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 12 THEN 1 ELSE 0 END)"
        synonyms: [post deletions, deleted posts]
        desc: "Count of posts deleted (type ID 12)."
      - id: undeletion_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 13 THEN 1 ELSE 0 END)"
        synonyms: [restored deletions, undeleted posts]
        desc: "Count of posts undeleted (type ID 13)."
      - id: lock_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 14 THEN 1 ELSE 0 END)"
        synonyms: [post locks, locked posts]
        desc: "Count of posts locked (type ID 14)."
      - id: unlock_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 15 THEN 1 ELSE 0 END)"
        synonyms: [post unlocks, unlocked posts]
        desc: "Count of posts unlocked (type ID 15)."
      - id: community_owned_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 16 THEN 1 ELSE 0 END)"
        synonyms: [community wiki events, wiki conversions]
        desc: "Count of posts marked as community owned (type ID 16)."
      - id: merge_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 19 THEN 1 ELSE 0 END)"
        synonyms: [question merges, duplicate merges]
        desc: "Count of questions merged with another post (type ID 19)."
      - id: notice_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (33, 34) THEN 1 ELSE 0 END)"
        synonyms: [post notices, notice changes]
        desc: "Count of post notices added or removed (type IDs 33, 34)."
      - id: migration_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (35, 36) THEN 1 ELSE 0 END)"
        synonyms: [site migrations, cross-site moves]
        desc: "Count of posts migrated in or away from another site (type IDs 35, 36)."
      - id: twitter_share_events
        expr: "SUM(CASE WHEN PostHistoryTypeId = 25 THEN 1 ELSE 0 END)"
        synonyms: [twitter shares, social shares]
        desc: "Count of posts shared on Twitter (type ID 25)."
      - id: moderation_action_events
        expr: "SUM(CASE WHEN PostHistoryTypeId IN (10, 11, 12, 13, 14, 15, 16, 19, 33, 34) THEN 1 ELSE 0 END)"
        synonyms: [moderator actions, moderator workload, moderation workload]
        desc: "Count of moderation actions: closures, reopenings, deletions, undeletions, locks, unlocks, community ownership, merges, and notices (type IDs 10-16, 19, 33, 34)."
      - id: moderation_action_share
        expr: "CAST(SUM(CASE WHEN PostHistoryTypeId IN (10, 11, 12, 13, 14, 15, 16, 19, 33, 34) THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(Id), 0)"
        synonyms: [moderation rate, moderation percentage, moderation mix]
        desc: "Share of all history events that are moderation actions."
      - id: body_edits_per_original_post
        expr: "CAST(SUM(CASE WHEN PostHistoryTypeId = 5 THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(SUM(CASE WHEN PostHistoryTypeId = 2 THEN 1 ELSE 0 END), 0)"
        synonyms: [body revision rate, content revision rate, body edit ratio]
        desc: "Ratio of body edit events (type 5) to initial body set events (type 2), a measure of content revision intensity."
      - id: comment_provided_events
        expr: "COUNT(CASE WHEN NOT Comment IS NULL AND LTRIM(RTRIM(Comment)) <> '' THEN Id END)"
        synonyms: [events with comments, documented edits, explained changes]
        desc: "Count of history events where the editor entered a non-blank explanatory comment."
      - id: comment_rate
        expr: "CAST(COUNT(CASE WHEN NOT Comment IS NULL AND LTRIM(RTRIM(Comment)) <> '' THEN Id END) AS REAL(18, 4)) / NULLIF(COUNT(Id), 0)"
        synonyms: [comment coverage, explanation rate, commented edit share]
        desc: "Share of history events that include a non-blank editor comment."
      - id: text_populated_events
        expr: "COUNT(CASE WHEN NOT Text IS NULL AND LTRIM(RTRIM(Text)) <> '' THEN Id END)"
        synonyms: [events with content, non-empty text events]
        desc: "Count of history events where the post text (title or body) is non-blank."
      - id: avg_text_length
        expr: "AVG(CAST(LENGTH(CAST(Text AS TEXT)) AS REAL(18, 2)))"
        synonyms: [average content length, mean post length, avg body length]
        desc: "Average character length of the post text stored at each history event."
      - id: events_missing_user
        expr: "COUNT(CASE WHEN UserId IS NULL THEN Id END)"
        synonyms: [unattributed events, events without user, missing editor events]
        desc: "Count of history events where no UserId is recorded."
  - table_name: postLinks
    name: "Community Post Relationship Links"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - CreationDate (nvarchar): Creation Date; the creation date of the post link (confirmed by a person)
        observed: 11,102 rows, 0% empty, 9,450 distinct, range 2010-07-21 14:47:33.0 .. 2014-09-13 20:54:31.0, format YYYY-MM-DD hh:mm:ss
      - Id (bigint): the post link id (confirmed by a person)
        observed: 11,102 rows, 0% empty, 11,102 distinct, range 108 .. 3356789
      - LinkTypeId (bigint): Link Type Id; the id of the link type (confirmed by a person)
        observed: 11,102 rows, 0% empty, 2 distinct, range 1 .. 3
        values: '1' (10,186) = Related link between two posts, not a duplicate; '3' (916) = Duplicate link marking one question as a duplicate
      - PostId (bigint): Post Id; the post id (confirmed by a person)
        observed: 11,102 rows, 0% empty, 7,604 distinct, range 4 .. 115360
      - RelatedPostId (bigint): Related Post Id; the id of the related post (confirmed by a person)
        observed: 11,102 rows, 0% empty, 5,177 distinct, range 1 .. 115163
    joins:
      - target_table: posts
        condition: "LEFT JOIN posts ON postLinks.PostId = posts.Id"
        cardinality: many_to_one
      - target_table: posts
        condition: "LEFT JOIN posts ON postLinks.RelatedPostId = posts.Id"
        cardinality: many_to_one
    measures:
      - id: link_count
        expr: "COUNT(Id)"
        synonyms: [total links, number of post links, link volume]
        desc: "Total number of post link records, covering both related links and duplicate links."
      - id: duplicate_link_count
        expr: "SUM(CASE WHEN LinkTypeId = 3 THEN 1 ELSE 0 END)"
        synonyms: [duplicate questions, marked duplicates, duplicate links]
        desc: "Number of post links where LinkTypeId is 3, marking one question as a duplicate of another."
      - id: related_link_count
        expr: "SUM(CASE WHEN LinkTypeId = 1 THEN 1 ELSE 0 END)"
        synonyms: [related posts links, cross-references, related content links]
        desc: "Number of post links where LinkTypeId is 1, a related link between two posts that is not a duplicate."
      - id: duplicate_link_share
        expr: "CAST(SUM(CASE WHEN LinkTypeId = 3 THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(Id), 0)"
        synonyms: [duplicate rate, percent duplicate links, duplicate proportion]
        desc: "Share of all post links that are duplicate links (LinkTypeId 3)."
      - id: distinct_source_posts
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with links, linking posts, unique source posts]
        desc: "Count of distinct posts that contain at least one link as the source post."
      - id: distinct_related_posts
        expr: "COUNT(DISTINCT RelatedPostId)"
        synonyms: [linked target posts, unique related posts, referenced posts]
        desc: "Count of distinct posts that are the target of at least one link."
      - id: avg_links_per_source_post
        expr: "CAST(COUNT(Id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [links per post, average link density, mean links per post]
        desc: "Average number of post links per distinct source post."
  - table_name: posts
    name: "Community Forum Posts Activity"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - AcceptedAnswerId (bigint): Accepted Answer Id; the accepted answer id of the post (confirmed by a person)
        observed: 91,966 rows, 84% empty, 14,697 distinct, range 5 .. 115345
      - AnswerCount (bigint): Answer Count; the total number of answers of the post (confirmed by a person)
        observed: 91,966 rows, 53.3% empty, 31 distinct, range 0 .. 136
      - Body (nvarchar): the body of the post (confirmed by a person)
        observed: 91,966 rows, 0.2% empty, 91,732 distinct, range 

<p>If I have understood correctly, then the problem is to ... .. Xorshift is a class of simple, extremely fast random number ...
      - ClosedDate (nvarchar): Closed Date; the closed date of the post. Values: commonsense evidence: if ClosedDate is null or empty, it means this post is not well-finished if CloseDate is not null or empty, it means this post has well-finished. (confirmed by a person)
        observed: 91,966 rows, 98.2% empty, 1,610 distinct, range 2010-07-19 20:19:46.0 .. 2014-09-13 19:29:33.0, format YYYY-MM-DD hh:mm:ss
      - CommentCount (bigint): Comment Count; the total number of comments of the post (confirmed by a person)
        observed: 91,966 rows, 0% empty, 39 distinct, range 0 .. 45
      - CommunityOwnedDate (nvarchar): Community Owned Date; the community owned date (confirmed by a person)
        observed: 91,966 rows, 97.3% empty, 1,938 distinct, range 2010-07-19 19:13:28.0 .. 2014-09-11 14:06:19.0, format YYYY-MM-DD hh:mm:ss
      - CreaionDate (nvarchar): Creation Date; the creation date of the post (confirmed by a person)
        observed: 91,966 rows, 0% empty, 91,255 distinct, range 2009-02-02 14:21:12.0 .. 2014-09-14 02:09:23.0, format YYYY-MM-DD hh:mm:ss
      - FavoriteCount (bigint): Favorite Count; the total number of favorites of the post. Values: commonsense evidence: more favorite count refers to more valuable posts. (confirmed by a person)
        observed: 91,966 rows, 85.6% empty, 77 distinct, range 0 .. 233
      - Id (bigint): the post id (confirmed by a person)
        observed: 91,966 rows, 0% empty, 91,966 distinct, range 1 .. 115378
      - LasActivityDate (nvarchar): Last Activity Date; the last activity date (confirmed by a person)
        observed: 91,966 rows, 0% empty, 72,647 distinct, range 2009-02-02 14:24:31.0 .. 2014-09-14 02:54:13.0, format YYYY-MM-DD hh:mm:ss
      - LastEditDate (nvarchar): Last Edit Date; the last edit date (confirmed by a person)
        observed: 91,966 rows, 51% empty, 44,925 distinct, range 2010-07-19 19:21:15.0 .. 2014-09-14 02:54:13.0, format YYYY-MM-DD hh:mm:ss
      - LastEditorDisplayName (nvarchar): Last Editor Display Name; the display name of the last editor (confirmed by a person)
        observed: 91,966 rows, 99.5% empty, 59 distinct
      - LastEditorUserId (bigint): Last Editor User Id; the id of the last editor (confirmed by a person)
        observed: 91,966 rows, 51.5% empty, 6,578 distinct, range -1 .. 55733
      - OwnerDisplayName (nvarchar): Owner Display Name; the display name of the post owner (confirmed by a person)
        observed: 91,966 rows, 97.3% empty, 1,603 distinct
      - OwnerUserId (bigint): Owner User Id; the id of the owner user (confirmed by a person)
        observed: 91,966 rows, 1.5% empty, 21,979 distinct, range -1 .. 55746
      - ParentId (bigint): the id of the parent post. Values: commonsense evidence: If the parent id is null, the post is the root post. Otherwise, the post is the child post of other post. (confirmed by a person)
        observed: 91,966 rows, 48.1% empty, 29,006 distinct, range 1 .. 115375
      - PostTypeId (bigint): Post Type Id; the id of the post type (confirmed by a person)
        observed: 91,966 rows, 0% empty, 7 distinct, range 1 .. 7
        values: '2' (47,755) = Answer contributed to a question; '1' (42,912) = Question posted by a community member; '5' (640) = Tag wiki, the full description for a tag; '4' (639) = Tag wiki excerpt, a short tag description; '6' (9) = Moderator nomination post; '3' (6) = Orphaned tag wiki no longer attached to a tag; '7' (5) = Wiki placeholder for a not-yet-written wiki
      - Score (bigint): the score of the post (confirmed by a person)
        observed: 91,966 rows, 0% empty, 130 distinct, range -19 .. 192
      - Tags (nvarchar): the tag of the post (confirmed by a person)
        observed: 91,966 rows, 53.3% empty, 28,528 distinct, range <absolute-risk> .. <z-test>
      - Title (nvarchar): the title of the post (confirmed by a person)
        observed: 91,966 rows, 53.3% empty, 42,869 distinct, range   How to perform pooled cross-sectional time series analysis... .. ΓÇ£The statistician should set the probability of Type I err...
      - ViewCount (bigint): View Count; the view count of the post. Values: commonsense evidence: Higher view count means the post has higher popularity (confirmed by a person)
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
    measures:
      - id: FavoriteCount
        expr: "SUM(FavoriteCount)"
        synonyms: [favorites, bookmark count, saved count]
        desc: "The number of times users have marked the post as a favorite."
      - id: CommentCount
        expr: "SUM(CommentCount)"
        synonyms: [number of comments, comments total, discussion count]
        desc: "The total number of comments made on the post."
      - id: AnswerCount
        expr: "SUM(AnswerCount)"
        synonyms: [number of answers, responses count, answers total]
        desc: "The total number of answers submitted to the post."
      - id: ViewCount
        expr: "SUM(ViewCount)"
        synonyms: [views, page views, impressions]
        desc: "The number of times the post has been viewed."
      - id: Score
        expr: "SUM(Score)"
        synonyms: [net votes, vote score, rating]
        desc: "The net community vote score for the post, calculated as upvotes minus downvotes."
      - id: total_posts
        expr: "COUNT(Id)"
        synonyms: [post count, total content items, number of posts]
        desc: "Count of all post records across every post type."
      - id: total_questions
        expr: "COUNT(CASE WHEN PostTypeId = 1 THEN Id END)"
        synonyms: [question count, questions asked, number of questions]
        desc: "Count of posts with PostTypeId 1, which are questions posted by community members."
      - id: total_answers
        expr: "COUNT(CASE WHEN PostTypeId = 2 THEN Id END)"
        synonyms: [answer count, answers contributed, number of answers]
        desc: "Count of posts with PostTypeId 2, which are answers contributed to a question."
      - id: accepted_answer_rate
        expr: "COUNT(CASE WHEN PostTypeId = 1 AND NOT AcceptedAnswerId IS NULL THEN Id END) * 1.0 / NULLIF(COUNT(CASE WHEN PostTypeId = 1 THEN Id END), 0)"
        synonyms: [answer acceptance rate, percent questions accepted, accepted rate]
        desc: "Share of questions that have an accepted answer identifier, calculated as questions with AcceptedAnswerId divided by all questions."
      - id: questions_with_answers
        expr: "COUNT(CASE WHEN PostTypeId = 1 AND AnswerCount > 0 THEN Id END)"
        synonyms: [answered questions, questions receiving answers, responded questions]
        desc: "Count of questions whose AnswerCount is greater than zero."
      - id: total_views
        expr: "SUM(ViewCount)"
        synonyms: [view volume, total impressions, page views]
        desc: "Sum of view counts across all posts."
      - id: average_views_per_post
        expr: "AVG(CAST(ViewCount AS REAL))"
        synonyms: [avg views, mean views per post, average post reach]
        desc: "Mean view count per post, ignoring posts with null ViewCount."
      - id: total_score
        expr: "SUM(Score)"
        synonyms: [net votes, total votes, community score sum]
        desc: "Sum of net community vote scores across posts."
      - id: average_score_per_post
        expr: "AVG(CAST(Score AS REAL))"
        synonyms: [avg score, mean vote score, average rating]
        desc: "Mean net vote score per post."
      - id: total_favorites
        expr: "SUM(FavoriteCount)"
        synonyms: [favorite count, bookmarks, saves]
        desc: "Sum of favorite marks across all posts."
      - id: total_comments
        expr: "SUM(CommentCount)"
        synonyms: [comment volume, discussion count, number of comments]
        desc: "Sum of comments made on all posts."
      - id: average_comments_per_post
        expr: "AVG(CAST(CommentCount AS REAL))"
        synonyms: [avg comments, comments per post, discussion depth]
        desc: "Mean number of comments per post."
      - id: favorites_per_1000_views
        expr: "SUM(FavoriteCount) * 1000.0 / NULLIF(SUM(ViewCount), 0)"
        synonyms: [favorite rate, engagement per thousand views, favorites per view]
        desc: "Favorites normalized by views, expressed per 1000 views, as a popularity and engagement quality indicator."
      - id: closed_post_count
        expr: "COUNT(ClosedDate)"
        synonyms: [closed posts, locked posts, closed questions]
        desc: "Count of posts that have a closed date recorded."
      - id: community_owned_post_count
        expr: "COUNT(CommunityOwnedDate)"
        synonyms: [wiki posts, community wiki count, crowd-owned posts]
        desc: "Count of posts that have become community-owned."
      - id: distinct_post_owners
        expr: "COUNT(DISTINCT OwnerUserId)"
        synonyms: [active authors, unique contributors, unique post creators]
        desc: "Number of unique users who own at least one post."
      - id: distinct_last_editors
        expr: "COUNT(DISTINCT LastEditorUserId)"
        synonyms: [unique editors, active editors, editor count]
        desc: "Number of unique users recorded as the most recent editor of a post."
  - table_name: tags
    name: "Community Discussion Topic Tags"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Count (bigint): the count of posts that contain this tag. Values: more counts --> this tag is more popular (confirmed by a person)
        observed: 1,032 rows, 0% empty, 272 distinct, range 1 .. 7244
      - ExcerptPostId (bigint): Excerpt Post Id; the excerpt post id of the tag (confirmed by a person)
        observed: 1,032 rows, 42.2% empty, 596 distinct, range 2331 .. 114058
      - Id (bigint): the tag id (confirmed by a person)
        observed: 1,032 rows, 0% empty, 1,032 distinct, range 1 .. 1869
      - TagName (nvarchar): Tag Name; the name of the tag (confirmed by a person)
        observed: 1,032 rows, 0% empty, 1,032 distinct, range 2sls .. z-test
      - WikiPostId (bigint): Wiki Post Id; the wiki post id of the tag (confirmed by a person)
        observed: 1,032 rows, 42.2% empty, 596 distinct, range 2254 .. 114057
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
        synonyms: [usage count, tag frequency, number of uses]
        desc: "The number of times the tag has been applied to posts across the platform."
      - id: total_tags
        expr: "COUNT(Id)"
        synonyms: [tag count, number of tags, catalog size]
        desc: "Number of tag records in the catalog."
      - id: total_tag_applications
        expr: "SUM(\"Count\")"
        synonyms: [total tag usage, tag applications, total tag uses, post tag assignments]
        desc: "Sum of the number of times each tag has been applied to posts across the platform."
      - id: avg_tag_usage
        expr: "AVG(CAST(\"Count\" AS REAL(18, 2)))"
        synonyms: [average tag count, mean tag usage, average applications per tag]
        desc: "Average number of times a tag has been applied to posts."
      - id: max_tag_usage
        expr: "MAX(\"Count\")"
        synonyms: [peak tag usage, most used tag count, top tag usage]
        desc: "Highest number of times any single tag has been applied to posts."
      - id: tags_with_wiki
        expr: "COUNT(WikiPostId)"
        synonyms: [wiki tag count, documented tags, tags with wiki article]
        desc: "Number of tags that have an associated wiki post."
      - id: wiki_coverage_pct
        expr: "100.0 * COUNT(WikiPostId) / NULLIF(COUNT(*), 0)"
        synonyms: [wiki coverage, percent tags with wiki, wiki completion rate]
        desc: "Percentage of tags that have an associated wiki post."
      - id: tags_with_excerpt
        expr: "COUNT(ExcerptPostId)"
        synonyms: [excerpt tag count, tags with summary, tags with excerpt]
        desc: "Number of tags that have an associated excerpt post."
      - id: excerpt_coverage_pct
        expr: "100.0 * COUNT(ExcerptPostId) / NULLIF(COUNT(*), 0)"
        synonyms: [excerpt coverage, percent tags with excerpt, summary coverage rate]
        desc: "Percentage of tags that have an associated excerpt post."
      - id: distinct_wiki_posts
        expr: "COUNT(DISTINCT WikiPostId)"
        synonyms: [unique wiki posts, wiki article count]
        desc: "Number of unique posts serving as wiki articles for tags."
      - id: avg_usage_tags_with_wiki
        expr: "AVG(CASE WHEN NOT WikiPostId IS NULL THEN CAST(\"Count\" AS REAL(18, 2)) END)"
        synonyms: [documented tag usage, average usage of wiki tags]
        desc: "Average number of post applications for tags that have a wiki post."
      - id: tags_with_wiki_and_excerpt
        expr: "COUNT(CASE WHEN NOT WikiPostId IS NULL AND NOT ExcerptPostId IS NULL THEN Id END)"
        synonyms: [tags with full documentation, wiki and excerpt tags, complete tag documentation count]
        desc: "Number of tags that have both a wiki post and an excerpt post."
  - table_name: users
    name: "Developer Community Member Accounts"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - AboutMe (nvarchar): About Me; the self introduction of the user (confirmed by a person)
        observed: 40,325 rows, 76.7% empty, 9,094 distinct
      - AccountId (bigint): Account Id; the unique id of the account (confirmed by a person)
        observed: 40,325 rows, 0% empty, 40,325 distinct, range -1 .. 5027354
      - Age (bigint) [unit: years]: user's age. Values:  teenager: 13-18  adult: 19-65  elder: > 65 (confirmed by a person)
        observed: 40,325 rows, 79.4% empty, 70 distinct, unit years
      - CreationDate (nvarchar): Creation Date; the creation date of the user account (confirmed by a person)
        observed: 40,325 rows, 0% empty, 40,315 distinct, range 2010-07-19 06:55:26.0 .. 2014-09-14 01:01:44.0, format YYYY-MM-DD hh:mm:ss
      - DisplayName (nvarchar): Display Name; the user's display name (confirmed by a person)
        observed: 40,325 rows, 0% empty, 34,875 distinct
      - DownVotes (bigint): the number of downvotes (confirmed by a person)
        observed: 40,325 rows, 0% empty, 76 distinct, range 0 .. 1920
      - Id (bigint): the user id (confirmed by a person)
        observed: 40,325 rows, 0% empty, 40,325 distinct, range -1 .. 55747
      - LastAccessDate (nvarchar): Last Access Date; the last access date of the user account (confirmed by a person)
        observed: 40,325 rows, 0% empty, 40,287 distinct, range 2010-07-19 06:55:26.0 .. 2014-09-14 03:05:57.0, format YYYY-MM-DD hh:mm:ss
      - Location (nvarchar): user's location (confirmed by a person)
        observed: 40,325 rows, 71% empty, 2,421 distinct
      - ProfileImageUrl (nvarchar): Profile Image Url; the profile image url (confirmed by a person)
        observed: 40,325 rows, 59.1% empty, 13,115 distinct
      - Reputation (bigint): the user's reputation. Values: commonsense evidence: The user with higher reputation has more influence. (confirmed by a person)
        observed: 40,325 rows, 0% empty, 965 distinct, range 1 .. 87393
      - UpVotes (bigint): the number of upvotes (confirmed by a person)
        observed: 40,325 rows, 0% empty, 332 distinct, range 0 .. 11442
      - Views (bigint): the number of views (confirmed by a person)
        observed: 40,325 rows, 0% empty, 362 distinct, range 0 .. 20932
      - WebsiteUrl (nvarchar): Website Url; the website url of the user account (confirmed by a person)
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
    measures:
      - id: DownVotes
        expr: "SUM(DownVotes)"
        synonyms: [downvote count, negative votes, down-vote total]
        desc: "The total number of downvotes cast by or associated with the user."
      - id: UpVotes
        expr: "SUM(UpVotes)"
        synonyms: [upvote count, positive votes, up-vote total]
        desc: "The total number of upvotes cast by or associated with the user."
      - id: Views
        expr: "SUM(Views)"
        synonyms: [profile views, view count, page views]
        desc: "The number of times the user's profile has been viewed."
      - id: Reputation
        expr: "SUM(Reputation)"
        synonyms: [user score, reputation points, karma]
        desc: "The numeric reputation score the user has earned through platform activity."
      - id: total_members
        expr: "COUNT(Id)"
        synonyms: [member count, total users, registered members, user count]
        desc: "Count of registered user records in the community."
      - id: distinct_accounts
        expr: "COUNT(DISTINCT AccountId)"
        synonyms: [unique accounts, account count]
        desc: "Count of unique account identifiers linked to user records."
      - id: total_reputation
        expr: "SUM(Reputation)"
        synonyms: [reputation sum, aggregate reputation]
        desc: "Sum of reputation scores earned by all members."
      - id: average_reputation
        expr: "AVG(CAST(Reputation AS REAL(18, 2)))"
        synonyms: [mean reputation, avg reputation score]
        desc: "Mean reputation score per member."
      - id: total_upvotes
        expr: "SUM(UpVotes)"
        synonyms: [upvote count, likes received]
        desc: "Sum of upvotes cast by or associated with members."
      - id: total_downvotes
        expr: "SUM(DownVotes)"
        synonyms: [downvote count, dislikes received]
        desc: "Sum of downvotes cast by or associated with members."
      - id: net_votes
        expr: "SUM(UpVotes) - SUM(DownVotes)"
        synonyms: [net vote score, vote balance]
        desc: "Total upvotes minus total downvotes across members."
      - id: upvote_ratio
        expr: "CAST(SUM(UpVotes) AS REAL(18, 4)) / NULLIF(SUM(UpVotes) + SUM(DownVotes), 0)"
        synonyms: [approval ratio, positive vote share]
        desc: "Share of all votes that are upvotes, ranging from 0 to 1."
      - id: total_profile_views
        expr: "SUM(Views)"
        synonyms: [profile views, views total]
        desc: "Sum of times member profiles have been viewed."
      - id: average_profile_views
        expr: "CAST(SUM(Views) AS REAL(18, 2)) / NULLIF(COUNT(Id), 0)"
        synonyms: [views per member, avg profile views]
        desc: "Mean number of profile views per registered member."
      - id: average_age
        expr: "AVG(CAST(Age AS REAL(18, 2)))"
        synonyms: [mean age, avg member age]
        desc: "Mean self-reported age across members who provided an age."
      - id: members_with_age
        expr: "COUNT(Age)"
        synonyms: [age disclosure count]
        desc: "Count of members who entered an age value."
      - id: members_with_location
        expr: "COUNT(NULLIF(LTRIM(RTRIM(Location)), ''))"
        synonyms: [located members, members with location info]
        desc: "Count of members who entered a non-blank location."
      - id: members_with_profile_image
        expr: "COUNT(NULLIF(LTRIM(RTRIM(ProfileImageUrl)), ''))"
        synonyms: [avatar count, members with avatar]
        desc: "Count of members with a non-blank profile image URL."
      - id: members_with_about_me
        expr: "COUNT(NULLIF(LTRIM(RTRIM(AboutMe)), ''))"
        synonyms: [members with bio, profile bio count]
        desc: "Count of members who wrote a non-blank biography."
      - id: members_with_website
        expr: "COUNT(NULLIF(LTRIM(RTRIM(WebsiteUrl)), ''))"
        synonyms: [members with homepage, website listing count]
        desc: "Count of members who listed a non-blank website URL."
      - id: profile_completeness_rate
        expr: "(CAST(COUNT(NULLIF(LTRIM(RTRIM(Location)), '')) AS REAL(18, 4)) + CAST(COUNT(NULLIF(LTRIM(RTRIM(ProfileImageUrl)), '')) AS REAL(18, 4)) + CAST(COUNT(NULLIF(LTRIM(RTRIM(AboutMe)), '')) AS REAL(18, 4)) + CAST(COUNT(NULLIF(LTRIM(RTRIM(WebsiteUrl)), '')) AS REAL(18, 4))) / NULLIF(4.0 * COUNT(Id), 0)"
        synonyms: [profile fill rate, profile completion]
        desc: "Average share of the four optional profile fields (location, image, bio, website) that members have filled in."
      - id: average_account_lifespan_days
        expr: "AVG(CAST(CAST((JULIANDAY(DATETIME(LastAccessDate)) - JULIANDAY(DATETIME(CreationDate))) AS INTEGER) AS REAL(18, 2)))"
        synonyms: [average tenure days, avg days active span, average membership duration]
        desc: "Mean number of days between account creation and most recent access."
  - table_name: votes
    name: "Community Content Voting Activity"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - BountyAmount (bigint): Bounty Amount; the amount of bounty (confirmed by a person)
        observed: 38,930 rows, 99.7% empty, 6 distinct, range 0 .. 200
        values: '50' (53) = Bounty of 50 reputation points offered; '100' (30) = Bounty of 100 reputation points offered; '25' (12) = Bounty of 25 reputation points offered; '150' (3) = Bounty of 150 reputation points offered; '0' (2) = No reputation bounty offered; '200' (1) = Bounty of 200 reputation points offered
      - CreationDate (nvarchar): Creation Date; the creation date of the vote (confirmed by a person)
        observed: 38,930 rows, 0% empty, 287 distinct, range 2010-07-19 .. 2011-05-01, format YYYY-MM-DD
      - Id (bigint): the vote id (confirmed by a person)
        observed: 38,930 rows, 0% empty, 38,930 distinct, range 1 .. 43538
      - PostId (bigint): Post Id; the id of the post that is voted (confirmed by a person)
        observed: 38,930 rows, 0% empty, 8,584 distinct, range 1 .. 16921
      - UserId (bigint): User Id; the id of the voter (confirmed by a person)
        observed: 38,930 rows, 91.2% empty, 509 distinct, range 5 .. 11954
      - VoteTypeId (bigint): Vote Type Id; the id of the vote type (confirmed by a person)
        observed: 38,930 rows, 0% empty, 10 distinct, range 1 .. 16
        values: '2' (33,323) = Upvote on a post; '5' (3,365) = Favorited post by a user; '1' (1,451) = Accepted answer by original asker; '3' (444) = Downvote on a post; '16' (111) = Approval of suggested post edit; '15' (72) = Moderator review or moderation action; '8' (60) = Bounty started on a post; '9' (59) = Bounty closed, awarded to answer; '11' (44) = Post undeleted by moderator; '10' (1) = Post deleted by moderator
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
        desc: "The reputation points offered as a bounty to incentivize an answer to a question."
      - id: total_votes
        expr: "COUNT(Id)"
        synonyms: [vote count, number of votes, total vote records]
        desc: "Count of all vote records cast on posts."
      - id: distinct_voters
        expr: "COUNT(DISTINCT UserId)"
        synonyms: [unique voters, active voters, voting users]
        desc: "Count of unique users who cast at least one attributed vote. Null UserId values are excluded."
      - id: distinct_posts_voted
        expr: "COUNT(DISTINCT PostId)"
        synonyms: [posts with votes, unique posts voted, voted post count]
        desc: "Count of unique posts (questions or answers) that received at least one vote."
      - id: upvote_count
        expr: "SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END)"
        synonyms: [upvotes, positive votes, up votes]
        desc: "Number of votes with VoteTypeId 2, which is an upvote on a post."
      - id: downvote_count
        expr: "SUM(CASE WHEN VoteTypeId = 3 THEN 1 ELSE 0 END)"
        synonyms: [downvotes, negative votes, down votes]
        desc: "Number of votes with VoteTypeId 3, which is a downvote on a post."
      - id: net_vote_score
        expr: "SUM(CASE WHEN VoteTypeId = 2 THEN 1 WHEN VoteTypeId = 3 THEN -1 ELSE 0 END)"
        synonyms: [net votes, vote balance, net sentiment score]
        desc: "Upvotes minus downvotes. Other vote types contribute zero."
      - id: upvote_downvote_ratio
        expr: "CAST(SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END) AS REAL(18, 2)) / NULLIF(SUM(CASE WHEN VoteTypeId = 3 THEN 1 ELSE 0 END), 0)"
        synonyms: [up/down ratio, approval ratio, upvote ratio]
        desc: "Upvotes divided by downvotes. Returns null when there are no downvotes."
      - id: upvote_share
        expr: "CAST(SUM(CASE WHEN VoteTypeId = 2 THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(Id), 0)"
        synonyms: [upvote percentage, upvote rate, positive vote share]
        desc: "Upvotes as a share of all votes in the selected scope."
      - id: favorite_count
        expr: "SUM(CASE WHEN VoteTypeId = 5 THEN 1 ELSE 0 END)"
        synonyms: [favorites, favorited posts, bookmark count]
        desc: "Number of votes with VoteTypeId 5, which records a user favoriting a post."
      - id: accepted_answer_count
        expr: "SUM(CASE WHEN VoteTypeId = 1 THEN 1 ELSE 0 END)"
        synonyms: [accepted answers, answer acceptances, accepted count]
        desc: "Number of votes with VoteTypeId 1, which records an answer accepted by the original asker."
      - id: bounty_started_count
        expr: "SUM(CASE WHEN VoteTypeId = 8 THEN 1 ELSE 0 END)"
        synonyms: [bounty starts, bounties opened, started bounties]
        desc: "Number of votes with VoteTypeId 8, which records a bounty being started on a post."
      - id: bounty_closed_count
        expr: "SUM(CASE WHEN VoteTypeId = 9 THEN 1 ELSE 0 END)"
        synonyms: [bounties awarded, closed bounties, bounty awards]
        desc: "Number of votes with VoteTypeId 9, which records a bounty closed and awarded to an answer."
      - id: total_bounty_points
        expr: "SUM(BountyAmount)"
        synonyms: [bounty total, reputation offered, bounty points sum]
        desc: "Sum of reputation points offered as bounties across vote records. Null bounty amounts are ignored."
      - id: average_bounty_amount
        expr: "AVG(CAST(BountyAmount AS REAL(18, 2)))"
        synonyms: [mean bounty, average bounty points, avg bounty]
        desc: "Average reputation bounty offered per vote record that carries a bounty amount."
      - id: moderation_action_count
        expr: "SUM(CASE WHEN VoteTypeId IN (10, 11, 15) THEN 1 ELSE 0 END)"
        synonyms: [moderator actions, moderation events, mod actions]
        desc: "Number of votes with VoteTypeId 10 (post deleted), 11 (post undeleted), or 15 (moderator review)."
      - id: suggested_edit_approval_count
        expr: "SUM(CASE WHEN VoteTypeId = 16 THEN 1 ELSE 0 END)"
        synonyms: [edit approvals, approved suggested edits, post edit approvals]
        desc: "Number of votes with VoteTypeId 16, which records approval of a suggested post edit."
      - id: votes_per_post
        expr: "CAST(COUNT(Id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT PostId), 0)"
        synonyms: [average votes per post, votes per question, engagement depth]
        desc: "Average number of vote records per distinct post in the selected scope."
      - id: votes_per_voter
        expr: "CAST(COUNT(UserId) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT UserId), 0)"
        synonyms: [average votes per user, voter intensity, votes per active user]
        desc: "Average number of attributed vote records per distinct voter. Votes without a UserId are excluded from the numerator."
      - id: attributed_vote_share
        expr: "CAST(COUNT(UserId) AS REAL(18, 4)) / NULLIF(COUNT(Id), 0)"
        synonyms: [user attribution rate, identified vote share, linked vote percentage]
        desc: "Share of vote records that carry a UserId, which measures how much voting can be linked to a user account."
      - id: active_voting_days
        expr: "COUNT(DISTINCT DATE(CreationDate))"
        synonyms: [days with votes, voting days, active days]
        desc: "Count of distinct calendar dates on which at least one vote was recorded."
