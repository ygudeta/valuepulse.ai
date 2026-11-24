semantic_models:
  - table_name: expense
    name: "Student Club Expense Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - approved (longtext) · expense approval indicator
        observed: 32 rows, 3.1% empty, 1 distinct, range true .. true
        values: 'true' (31) = Expense has been approved for reimbursement or payment.
        rule: Only 'true' observed; one row (3.1%) is empty, not a separate value.
      - cost (double) · expense monetary amount [unit: USD]
        observed: 32 rows, 0% empty, 21 distinct, range 6 .. 295.12, unit USD
        rule: Amounts are in USD.
      - expense_date (longtext) · date expense incurred
        observed: 32 rows, 0% empty, 17 distinct, range 2019-08-20 .. 2019-11-19, format YYYY-MM-DD
        rule: Stored as text in YYYY-MM-DD, so string order matches date order.
      - expense_description (longtext) · expense purpose explanation
        observed: 32 rows, 0% empty, 12 distinct, range Alumni Glass .. Water, Veggie tray, supplies
        rule: Free text with only 12 distinct values across 32 rows; repeats are common.
      - expense_id (longtext) · unique expense identifier
        observed: 32 rows, 0% empty, 32 distinct, range rec017x6R3hQqkLAo .. recytertXPNtYtkC3
        rule: All 32 values distinct, one per row.
      - link_to_budget (longtext) · linked budget record reference
        observed: 32 rows, 0% empty, 24 distinct, range rec0QmEc3cSQFQ6V2 .. recZuCiQzCDAs4zDQ
        rule: 24 distinct budgets across 32 rows, so several expenses share a budget.
        points to: many rows here → one budget row (join budget.budget_id)
      - link_to_member (longtext) · linked member reference
        observed: 32 rows, 0% empty, 3 distinct, range rec4BLdZHS2Blfp4v .. recro8T1MPMwRadVH
        points to: many rows here → one member row (join member.member_id)
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.expense.link_to_member = student_club.member.member_id"
        cardinality: many_to_one
      - target_table: budget
        condition: "LEFT JOIN student_club.budget ON student_club.expense.link_to_budget = student_club.budget.budget_id"
        cardinality: many_to_one
    measures:
      - id: cost
        expr: "SUM(cost)"
        synonyms: [expense amount, amount spent, expense value]
        desc: "The monetary amount of the expense."
      - id: total_expense_amount
        expr: "SUM(cost)"
        synonyms: [total spending, total cost, total expenses, spend total]
        desc: "Sum of the cost of all expense transactions in USD."
      - id: expense_transaction_count
        expr: "COUNT(expense_id)"
        synonyms: [number of expenses, expense count, transaction count]
        desc: "Count of individual expense records."
      - id: average_expense_amount
        expr: "AVG(cost)"
        synonyms: [average cost, mean expense, avg spend per expense]
        desc: "Average cost per expense transaction in USD."
      - id: min_expense_amount
        expr: "MIN(cost)"
        synonyms: [smallest expense, lowest cost, minimum spend]
        desc: "Smallest single expense cost in USD."
      - id: max_expense_amount
        expr: "MAX(cost)"
        synonyms: [largest expense, highest cost, maximum spend]
        desc: "Largest single expense cost in USD."
      - id: approved_expense_amount
        expr: "SUM(CASE WHEN approved = 'true' THEN cost ELSE 0 END)"
        synonyms: [approved spend, approved costs, reimbursable amount]
        desc: "Sum of cost for expenses flagged as approved ('true') for reimbursement or payment."
      - id: distinct_budget_count
        expr: "COUNT(DISTINCT link_to_budget)"
        synonyms: [budgets used, number of budgets charged, active budget count]
        desc: "Number of distinct budget records that expenses are charged against."
      - id: distinct_member_count
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [members with expenses, submitter count, active spenders]
        desc: "Number of distinct members who incurred or submitted expenses."
  - table_name: income
    name: "Club Revenue and Funding Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - amount (bigint) · income amount in USD [unit: USD]
        observed: 36 rows, 0% empty, 4 distinct, range 50 .. 3000, unit USD
        values: '50' (33) = Income received of 50 units; most common amount; '200' (1) = Income received of 200 units; single occurrence; '3000' (1) = Income received of 3000 units; single occurrence; '1000' (1) = Income received of 1000 units; single occurrence
        rule: Heavily concentrated: 33 of 36 rows equal 50.
      - date_received (longtext) · date income received
        observed: 36 rows, 0% empty, 29 distinct, range 2019-09-01 .. 2019-10-31, format YYYY-MM-DD
        rule: Format YYYY-MM-DD; all values fall between 2019-09-01 and 2019-10-31.
      - income_id (longtext) · unique income record identifier
        observed: 36 rows, 0% empty, 36 distinct, range rec0s9ZrO15zhzUeE .. reczYkzM4iPYdi8rh
      - link_to_member (longtext) · member reference key
        observed: 36 rows, 8.3% empty, 31 distinct
        rule: Blank for about 8% of rows. Several rows share a member, so 31 distinct values across 33 non-blank rows.
        points to: many rows here → one member row (join member.member_id)
      - notes (longtext) · free-text income remarks
        observed: 36 rows, 91.7% empty, 3 distinct, range Ad revenue for use on flyers used to advertise upcoming even... .. Secured donations to help pay for speaker gifts.
        rule: About 92% blank, so blank is the usual state rather than a data error.
      - source (longtext) · income origin or payer
        observed: 36 rows, 0% empty, 4 distinct, range Dues .. Sponsorship
        values: 'Dues' (33) = Membership fees paid by club members.; 'Fundraising' (1) = Money raised through club fundraising activities.; 'School Appropration' (1) = School-allocated funding; misspelled, meaning appropriation.; 'Sponsorship' (1) = Money contributed by an external sponsor.
        rule: 'School Appropration' is a misspelling in the data; filter on that exact spelling.
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.income.link_to_member = student_club.member.member_id"
        cardinality: many_to_one
    measures:
      - id: amount
        expr: "SUM(amount)"
        synonyms: [income amount, value, payment amount]
        desc: "The monetary value of the income received."
      - id: total_income
        expr: "SUM(amount)"
        synonyms: [total funds received, gross income, total collections]
        desc: "Sum of all income amounts received, in USD."
      - id: income_record_count
        expr: "COUNT(income_id)"
        synonyms: [number of income entries, transaction count, income records]
        desc: "Number of income records (one row per income_id)."
      - id: average_income_amount
        expr: "AVG(amount)"
        synonyms: [average income, mean income per entry, avg amount received]
        desc: "Average value of a single income record, in USD."
      - id: maximum_income_amount
        expr: "MAX(amount)"
        synonyms: [max income, largest single receipt]
        desc: "Largest single income amount received, in USD."
      - id: minimum_income_amount
        expr: "MIN(amount)"
        synonyms: [min income, smallest single receipt]
        desc: "Smallest single income amount received, in USD."
      - id: dues_income
        expr: "SUM(CASE WHEN source = 'Dues' THEN amount ELSE 0 END)"
        synonyms: [membership dues total, member fee income]
        desc: "Total income from membership dues (source = 'Dues'), in USD."
      - id: non_dues_income
        expr: "SUM(CASE WHEN source <> 'Dues' THEN amount ELSE 0 END)"
        synonyms: [other income, external funding total, fundraising and sponsorship income]
        desc: "Total income from all sources other than membership dues, in USD."
      - id: dues_share_of_income
        expr: "CAST(SUM(CASE WHEN source = 'Dues' THEN amount ELSE 0 END) AS REAL) / NULLIF(SUM(amount), 0)"
        synonyms: [dues percentage, dues mix, dues contribution ratio]
        desc: "Proportion of total income that comes from membership dues."
      - id: distinct_linked_members
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [unique contributing members, members who paid, active payer count]
        desc: "Count of unique member references associated with income records."
      - id: records_with_notes
        expr: "COUNT(CASE WHEN COALESCE(notes, '') <> '' THEN income_id END)"
        synonyms: [annotated income entries, commented records]
        desc: "Number of income records that contain a non-empty free-text note."
  - table_name: attendance
    name: "Student Club Event Attendance Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - link_to_event (longtext) · reference to event record
        observed: 326 rows, 0% empty, 17 distinct, range rec2N69DMcrqN9PJC .. reczhS8wix6Kzbp9P
        rule: Identifiers are record-style references; 17 distinct events across 326 rows, so events repeat.
        points to: many rows here → one event row (join event.event_id)
      - link_to_member (longtext) · reference to member record
        observed: 326 rows, 0% empty, 30 distinct, range rec280Sk7o31iG0Tx .. recZ4PkGERzl9ziHO
        rule: Identifiers are record-style references; 30 distinct members across 326 rows, so members repeat.
        points to: many rows here → one member row (join member.member_id)
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.attendance.link_to_member = student_club.member.member_id"
        cardinality: many_to_one
      - target_table: event
        condition: "LEFT JOIN student_club.event ON student_club.attendance.link_to_event = student_club.event.event_id"
        cardinality: many_to_one
    measures:
      - id: attendance_records
        expr: "COUNT(*)"
        synonyms: [attendance count, total check-ins, attendance total, participation records]
        desc: "Count of member-event attendance rows in the table."
      - id: unique_members_attended
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [active members, distinct attendees, members who attended, participating members]
        desc: "Count of distinct member references that appear in at least one attendance record."
      - id: unique_events_with_attendance
        expr: "COUNT(DISTINCT link_to_event)"
        synonyms: [events held, distinct events, events with turnout, event count]
        desc: "Count of distinct event references that have at least one attendance record."
      - id: avg_attendees_per_event
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT link_to_event), 0)"
        synonyms: [average turnout, mean event attendance, attendance per event, event turnout rate]
        desc: "Attendance records divided by distinct events with attendance, giving mean turnout per event."
      - id: avg_events_attended_per_member
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT link_to_member), 0)"
        synonyms: [average participation frequency, events per member, member engagement rate, mean events attended]
        desc: "Attendance records divided by distinct members with attendance, giving mean event participation frequency per member."
  - table_name: budget
    name: "Student Club Budget Tracker"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - amount (bigint) · allocated budget amount
        observed: 52 rows, 0% empty, 9 distinct, range 10 .. 350
      - budget_id (longtext) · unique budget record identifier
        observed: 52 rows, 0% empty, 52 distinct, range rec0QmEc3cSQFQ6V2 .. recZuCiQzCDAs4zDQ
        rule: Unique per row, with 52 distinct values in 52 rows.
        points to: many rows here → one expense row (join expense.link_to_budget)
      - category (longtext) · expense classification group
        observed: 52 rows, 0% empty, 5 distinct, range Advertisement .. Speaker Gifts
        values: 'Food' (22) = Expenses for food and refreshments at club events; 'Advertisement' (15) = Expenses for promoting events and club activities; 'Speaker Gifts' (7) = Tokens of appreciation given to guest speakers; 'Parking' (7) = Parking fees paid for club events; 'Club T-Shirts' (1) = Purchases of club apparel or merchandise
      - event_status (longtext) · event lifecycle state
        observed: 52 rows, 0% empty, 3 distinct, range Closed .. Planning
        values: 'Open' (23) = Event is active and still accepting participants or spending; 'Closed' (22) = Event has ended and its budget is settled; 'Planning' (7) = Event is in preparation and not yet started
        rule: Open means still accepting spending; Closed means budget settled; Planning means not yet started.
      - link_to_event (longtext) · associated event reference link
        observed: 52 rows, 0% empty, 23 distinct, range rec0akZnLLpGUloLH .. reczhS8wix6Kzbp9P
        rule: 23 distinct events across 52 rows, so several budget records share one event.
        points to: many rows here → one event row (join event.event_id)
      - remaining (double) · unspent budget balance
        observed: 52 rows, 0% empty, 22 distinct, range -24.25 .. 150
        rule: Negative values indicate spending above the allocated amount; appears to equal amount minus spent.
      - spent (double) · amount expended to date
        observed: 52 rows, 0% empty, 17 distinct, range 0 .. 327.07
    joins:
      - target_table: expense
        condition: "LEFT JOIN student_club.expense ON student_club.budget.budget_id = student_club.expense.link_to_budget"
        cardinality: many_to_one
      - target_table: event
        condition: "LEFT JOIN student_club.event ON student_club.budget.link_to_event = student_club.event.event_id"
        cardinality: many_to_one
    measures:
      - id: amount
        expr: "SUM(amount)"
        synonyms: [total amount, allocated amount, budget value]
        desc: "The total monetary amount allocated or recorded for the budget entry."
      - id: remaining
        expr: "SUM(remaining)"
        synonyms: [remaining balance, unspent amount, available budget]
        desc: "The portion of the budget amount that has not yet been spent."
      - id: spent
        expr: "SUM(spent)"
        synonyms: [amount spent, expenditure, actual spend]
        desc: "The amount of the budget that has been expended to date."
      - id: total_budget_amount
        expr: "SUM(amount)"
        synonyms: [total allocated budget, budget total, total funds allocated]
        desc: "Sum of all budget amounts allocated or recorded across budget entries."
      - id: total_spent
        expr: "SUM(spent)"
        synonyms: [total expenditure, amount spent, total disbursed]
        desc: "Sum of the amounts expended to date across all budget entries."
      - id: total_remaining
        expr: "SUM(remaining)"
        synonyms: [remaining balance, unspent budget, available funds]
        desc: "Sum of the unspent portion of budget amounts across all budget entries."
      - id: budget_utilization_rate
        expr: "CAST(SUM(spent) AS REAL) / NULLIF(SUM(amount), 0)"
        synonyms: [budget usage rate, percent of budget spent, spend ratio]
        desc: "Share of total budget amount that has been spent, calculated as total spent divided by total budget amount."
      - id: average_budget_amount
        expr: "AVG(amount)"
        synonyms: [mean budget, average allocation per record]
        desc: "Mean budget amount per budget entry."
      - id: average_spent_per_record
        expr: "AVG(spent)"
        synonyms: [average expenditure, mean spend per entry]
        desc: "Mean amount spent per budget entry."
      - id: budget_record_count
        expr: "COUNT(budget_id)"
        synonyms: [number of budget entries, budget line count]
        desc: "Number of budget records."
      - id: distinct_event_count
        expr: "COUNT(DISTINCT link_to_event)"
        synonyms: [event count, number of events funded, unique events]
        desc: "Number of unique events referenced by budget records."
      - id: over_budget_record_count
        expr: "SUM(CASE WHEN remaining < 0 THEN 1 ELSE 0 END)"
        synonyms: [overspent record count, records over budget, overspend count]
        desc: "Number of budget records whose remaining balance is negative, indicating overspending."
      - id: total_overspend_amount
        expr: "SUM(CASE WHEN remaining < 0 THEN -remaining ELSE 0 END)"
        synonyms: [total overspent, overrun amount, budget overrun]
        desc: "Sum of the absolute negative remaining balances, representing the total amount overspent beyond budget."
  - table_name: major
    name: "Student Academic Major Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - college (longtext) · Academic college offering the program
        observed: 113 rows, 0% empty, 8 distinct, range College of Agriculture and Applied Sciences .. School of Business
        values: 'College of Agriculture and Applied Sciences' (36) = Academic unit for agriculture and applied science majors.; 'College of Humanities and Social Sciences' (24) = Academic unit for humanities and social science majors.; 'College of Education & Human Services' (13) = Academic unit for education and human services majors.; 'College of Science' (12) = Academic unit for natural and physical science majors.; 'College of Natural Resources' (9) = Academic unit for environmental and natural resource majors.; 'School of Business' (7) = Academic unit for business and management majors.; 'College of Engineering' (6) = Academic unit for engineering majors.; 'College of the Arts' (6) = Academic unit for fine and performing arts majors.
        rule: Eight distinct values; each major maps to one college. Counts show College of Agriculture and Applied Sciences is most common (36 of 113).
      - department (longtext) · Responsible academic department
        observed: 113 rows, 0% empty, 47 distinct, range Aerospace Studies Program .. Wildland Resources Department
        rule: 47 distinct values; department names are finer-grained than college and may repeat across majors.
      - major_id (longtext) · Unique major identifier code
        observed: 113 rows, 0% empty, 113 distinct, range rec06DF6vZ1CyPKpc .. recZMGS3varqr5TOI
        rule: All 113 values are distinct; use as the row key for joins.
        points to: many rows here → one member row (join member.link_to_major)
      - major_name (longtext) · Academic major or field of study
        observed: 113 rows, 0% empty, 113 distinct, range Accounting .. Wildlife Ecology and Management
        rule: All 113 values are distinct, so each row is a unique major.
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.major.major_id = student_club.member.link_to_major"
        cardinality: many_to_one
    measures:
      - id: total_majors
        expr: "COUNT(*)"
        synonyms: [major count, number of majors, major records]
        desc: "Count of academic major records in the reference table."
      - id: distinct_departments
        expr: "COUNT(DISTINCT department)"
        synonyms: [department count, number of departments]
        desc: "Count of unique academic departments responsible for the listed majors."
      - id: distinct_colleges
        expr: "COUNT(DISTINCT college)"
        synonyms: [college count, number of colleges, school count]
        desc: "Count of unique colleges or schools offering the listed majors."
      - id: avg_majors_per_department
        expr: "CAST(COUNT(*) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT department), 0)"
        synonyms: [majors per department, department program density]
        desc: "Average number of majors per academic department, calculated as total majors divided by distinct departments."
  - table_name: member
    name: "Student Club Membership Roster"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - email (longtext) · member email address
        observed: 33 rows, 0% empty, 33 distinct
      - first_name (longtext) · member given name
        observed: 33 rows, 0% empty, 33 distinct
      - last_name (longtext) · member family name
        observed: 33 rows, 0% empty, 33 distinct
      - link_to_major (longtext) · linked major record reference
        observed: 33 rows, 3% empty, 26 distinct, range rec09LedkREyskCNv .. recxRBSgVYeSEGvyo
        rule: Opaque record IDs, not major names; join to a major or program table to get names. Empty values are missing.
        points to: many rows here → one major row (join major.major_id)
      - member_id (longtext) · unique member identifier
        observed: 33 rows, 0% empty, 33 distinct, range rec1x5zBFIqoOuPW8 .. recZN8afUWlE5fZHG
        rule: Unique key; one row per member.
        points to: many rows here → one expense row (join expense.link_to_member); many rows here → one attendance row (join attendance.link_to_member); many rows here → one income row (join income.link_to_member)
      - phone (longtext) · member telephone number
        observed: 33 rows, 0% empty, 33 distinct
      - position (longtext) · club role or position
        observed: 33 rows, 0% empty, 6 distinct, range Inactive .. Vice President
        values: 'Member' (26) = Regular club member with no leadership role; 'Inactive' (3) = Member currently not participating in club activities; 'President' (1) = Club president, top leadership role; 'Vice President' (1) = Second-in-command leader supporting the president; 'Treasurer' (1) = Officer responsible for club finances; 'Secretary' (1) = Officer responsible for club records and communications
        rule: 'Inactive' is a position value, not a role; exclude it when counting active members.
      - t_shirt_size (longtext) · preferred t-shirt size
        observed: 33 rows, 0% empty, 4 distinct, range Large .. X-Large
        values: 'Large' (13) = Member prefers large-sized apparel; 'Medium' (10) = Member prefers medium-sized apparel; 'X-Large' (8) = Member prefers extra-large-sized apparel; 'Small' (2) = Member prefers small-sized apparel
        rule: Text labels; alphabetical sorting does not follow size order (Large, Medium, Small, X-Large).
      - zip (bigint) · member postal ZIP code
        observed: 33 rows, 0% empty, 33 distinct
        rule: Stored as a number, so leading zeros may be lost; treat as a code for grouping, not a quantity.
        points to: many rows here → one zip_code row (join zip_code.zip_code)
    joins:
      - target_table: expense
        condition: "LEFT JOIN student_club.expense ON student_club.member.member_id = student_club.expense.link_to_member"
        cardinality: many_to_one
      - target_table: attendance
        condition: "LEFT JOIN student_club.attendance ON student_club.member.member_id = student_club.attendance.link_to_member"
        cardinality: many_to_one
      - target_table: income
        condition: "LEFT JOIN student_club.income ON student_club.member.member_id = student_club.income.link_to_member"
        cardinality: many_to_one
      - target_table: major
        condition: "LEFT JOIN student_club.major ON student_club.member.link_to_major = student_club.major.major_id"
        cardinality: many_to_one
      - target_table: zip_code
        condition: "LEFT JOIN student_club.zip_code ON student_club.member.zip = student_club.zip_code.zip_code"
        cardinality: many_to_one
    measures:
      - id: total_members
        expr: "COUNT(DISTINCT member_id)"
        synonyms: [member count, roster size, total enrollment]
        desc: "Count of distinct members in the roster, regardless of position or status."
      - id: active_members
        expr: "COUNT(DISTINCT CASE WHEN position <> 'Inactive' THEN member_id END)"
        synonyms: [active member count, participating members, current members]
        desc: "Count of distinct members whose position is not Inactive, meaning members currently participating in club activities."
      - id: inactive_members
        expr: "COUNT(DISTINCT CASE WHEN position = 'Inactive' THEN member_id END)"
        synonyms: [non-participating members, lapsed members, dormant members]
        desc: "Count of distinct members whose position is Inactive, meaning they are not currently participating in club activities."
      - id: inactive_member_rate
        expr: "CAST(COUNT(DISTINCT CASE WHEN position = 'Inactive' THEN member_id END) AS REAL) / NULLIF(COUNT(DISTINCT member_id), 0)"
        synonyms: [inactivity rate, dormancy rate, percent inactive]
        desc: "Share of distinct members whose position is Inactive, as a fraction of total members."
      - id: officer_count
        expr: "COUNT(DISTINCT CASE WHEN position IN ('President', 'Vice President', 'Treasurer', 'Secretary') THEN member_id END)"
        synonyms: [leadership count, number of officers, board members]
        desc: "Count of distinct members holding a leadership position: President, Vice President, Treasurer, or Secretary."
      - id: members_needing_large_or_xl_shirts
        expr: "COUNT(DISTINCT CASE WHEN t_shirt_size IN ('Large', 'X-Large') THEN member_id END)"
        synonyms: [large apparel demand, big shirt count, large and XL shirt demand]
        desc: "Count of distinct members whose preferred t-shirt size is Large or X-Large, useful for merchandise ordering."
      - id: distinct_zip_codes
        expr: "COUNT(DISTINCT zip)"
        synonyms: [geographic reach, unique ZIP count, ZIP coverage]
        desc: "Count of distinct ZIP codes represented among members, indicating geographic spread."
      - id: distinct_major_links
        expr: "COUNT(DISTINCT link_to_major)"
        synonyms: [unique majors, program count, distinct programs represented]
        desc: "Count of distinct major or program references linked to members."
  - table_name: event
    name: "Student Club Event Register"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - event_date (longtext) · event date and time
        observed: 42 rows, 0% empty, 41 distinct, range 2019-09-01T07:00:00 .. 2020-05-05T12:00:00, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text in YYYY-MM-DD hh:mm:ss format; ISO strings sort chronologically but need casting for date arithmetic.
      - event_id (longtext) · unique event record identifier
        observed: 42 rows, 0% empty, 42 distinct, range rec0akZnLLpGUloLH .. reczhS8wix6Kzbp9P
        rule: Unique key: 42 distinct values across 42 rows, so one row per event.
        points to: many rows here → one attendance row (join attendance.link_to_event); many rows here → one budget row (join budget.link_to_event)
      - event_name (longtext) · event title
        observed: 42 rows, 0% empty, 39 distinct, range April Meeting .. Yearly Wrap-up
      - location (longtext) · event venue or place
        observed: 42 rows, 14.3% empty, 12 distinct, range 100 W. Main Street .. Various locations
        values: 'MU 215' (19) = Campus room 215, likely in the Memorial Union; 'Campus Soccer/Lacrosse stadium' (3) = On-campus soccer and lacrosse sports venue; '900 E. Washington St.' (2) = Off-campus street address venue; 'Campus Football stadium' (2) = On-campus football sports venue; 'Conference Room BA 452' (2) = Campus conference room BA 452; '100 W. Main Street' (2) = Off-campus street address venue; 'Campus Common' (1) = Open outdoor campus gathering space; '258 S. Maple St.' (1) = Off-campus street address venue; 'Various locations' (1) = Multiple unspecified sites used for the event; '45 N. Smith St.' (1) = Off-campus street address venue; '1308 106th Ave.' (1) = Off-campus street address venue; 'Campus Baseball Stadium' (1) = On-campus baseball sports venue
        rule: Blank in 14.3% of rows; mixes on-campus room names with off-campus street addresses, so group carefully.
      - notes (longtext) · free-text event remarks
        observed: 42 rows, 52.4% empty, 15 distinct, range All active members can vote for new officers between 4pm-8pm... .. Volunteer opportunity to sort donations for distribution.
        rule: Blank in 52.4% of rows; exclude nulls before text analysis.
      - status (longtext) · event lifecycle stage
        observed: 42 rows, 0% empty, 3 distinct, range Closed .. Planning
        values: 'Closed' (18) = Event has concluded and is no longer active; 'Open' (13) = Event is active and accepting participation or activity; 'Planning' (11) = Event is being organized and has not yet occurred
        rule: Planning events have not yet occurred; Closed events have concluded, so filter by status before date-based counts.
      - type (longtext) · event category classification
        observed: 42 rows, 0% empty, 8 distinct, range Budget .. Social
        values: 'Meeting' (16) = Regular club business or member gathering; 'Guest Speaker' (7) = Talk or presentation by an invited speaker; 'Game' (6) = Sporting competition or match; 'Social' (4) = Informal event for club members to socialize; 'Community Service' (4) = Volunteer activity benefiting the local community; 'Election' (2) = Event for voting on club officers; 'Budget' (2) = Session to review or approve club finances; 'Registration' (1) = Session for member or event sign-up
    joins:
      - target_table: attendance
        condition: "LEFT JOIN student_club.attendance ON student_club.event.event_id = student_club.attendance.link_to_event"
        cardinality: many_to_one
      - target_table: budget
        condition: "LEFT JOIN student_club.budget ON student_club.event.event_id = student_club.budget.link_to_event"
        cardinality: many_to_one
    measures:
      - id: total_events
        expr: "COUNT(event_id)"
        synonyms: [event count, number of events, event volume]
        desc: "Count of all event records."
      - id: open_events
        expr: "COUNT(CASE WHEN status = 'Open' THEN event_id END)"
        synonyms: [active events, events accepting participation]
        desc: "Count of events with status Open, which are active and accepting participation or activity."
      - id: closed_events
        expr: "COUNT(CASE WHEN status = 'Closed' THEN event_id END)"
        synonyms: [concluded events, completed events]
        desc: "Count of events with status Closed, which have concluded and are no longer active."
      - id: planning_events
        expr: "COUNT(CASE WHEN status = 'Planning' THEN event_id END)"
        synonyms: [events in planning, upcoming events in preparation]
        desc: "Count of events with status Planning, which are being organized and have not yet occurred."
      - id: closed_event_rate
        expr: "CAST(COUNT(CASE WHEN status = 'Closed' THEN event_id END) * 1.0 AS REAL) / NULLIF(COUNT(event_id), 0)"
        synonyms: [percent closed, completion rate]
        desc: "Share of all events that have status Closed."
      - id: events_with_notes
        expr: "COUNT(CASE WHEN NOT notes IS NULL AND TRIM(notes) <> '' THEN event_id END)"
        synonyms: [events with remarks, annotated events]
        desc: "Count of events that have a non-empty free-text note recorded."
      - id: distinct_event_types
        expr: "COUNT(DISTINCT type)"
        synonyms: [type count, number of event categories]
        desc: "Number of different event type categories used."
      - id: distinct_locations
        expr: "COUNT(DISTINCT location)"
        synonyms: [location count, venues used]
        desc: "Number of different recorded event locations, excluding empty values."
  - table_name: zip_code
    name: "ZIP Code Geographic Reference Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - city (longtext) · city or municipality name
        observed: 41,877 rows, 0% empty, 18,729 distinct, range Aaronsburg .. Zwolle
      - county (longtext) · county or equivalent name
        observed: 41,877 rows, 0.2% empty, 1,973 distinct, range Abbeville County .. Ziebach County
        rule: About 0.2% of rows have no county; handle nulls when grouping or filtering by county.
      - short_state (longtext) · two-letter state code
        observed: 41,877 rows, 0% empty, 52 distinct, range AK .. WY
      - state (longtext) · full state name
        observed: 41,877 rows, 0% empty, 52 distinct, range Alabama .. Wyoming
      - type (longtext) · ZIP code delivery classification
        observed: 41,877 rows, 0% empty, 3 distinct, range PO Box .. Unique
        values: 'Standard' (29,973) = Regular ZIP code covering residential or business street delivery addresses; 'PO Box' (9,438) = ZIP code used only for post office box delivery; 'Unique' (2,466) = ZIP code assigned to a single organization or specific high-volume recipient
        rule: PO Box and Unique ZIPs serve boxes or single recipients, not street addresses; filter to Standard for residential or business geography.
      - zip_code (bigint) · numeric postal code
        observed: 41,877 rows, 0% empty, 41,877 distinct
        rule: Each row is a distinct ZIP code. Leading zeros are lost, so pad to five digits when matching text ZIPs.
        points to: many rows here → one member row (join member.zip)
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.zip_code.zip_code = student_club.member.zip"
        cardinality: many_to_one
    measures:
      - id: zip_code_count
        expr: "COUNT(zip_code)"
        synonyms: [number of zip codes, zip code records, ZIP count]
        desc: "Counts the number of ZIP code records in the lookup table."
      - id: distinct_zip_code_count
        expr: "COUNT(DISTINCT zip_code)"
        synonyms: [unique zip codes, distinct ZIP count]
        desc: "Counts the unique ZIP code values in the lookup table."
      - id: distinct_zip_prefix_count
        expr: "COUNT(DISTINCT LEFT(LPAD(CAST(zip_code AS TEXT), 5, '0'), 3))"
        synonyms: [unique ZIP3 count, distinct 3-digit prefixes, distinct SCF count]
        desc: "Counts the unique 3-digit ZIP prefixes after restoring leading zeros to a 5-digit ZIP."
      - id: zip_codes_missing_leading_zero
        expr: "SUM(CASE WHEN zip_code < 10000 THEN 1 ELSE 0 END)"
        synonyms: [leading zero lost count, short ZIP count]
        desc: "Counts ZIP codes stored as fewer than 5 digits, which indicates a lost leading zero."
