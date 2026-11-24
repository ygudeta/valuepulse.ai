semantic_models:
  - table_name: expense
    name: "Student Club Expense Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - approved (longtext): A true or false value indicating if the expense was approved. Values: true/ false (confirmed by a person)
        observed: 32 rows, 3.1% empty, 1 distinct, range true .. true
        values: 'true' (31) = Expense has been approved for reimbursement or payment.
      - cost (double): The dollar amount of the expense. Values: the unit is dollar (confirmed by a person)
        observed: 32 rows, 0% empty, 21 distinct, range 6 .. 295.12
      - expense_date (longtext): expense date; The date the expense was incurred. Values: e.g. YYYY-MM-DD (confirmed by a person)
        observed: 32 rows, 0% empty, 17 distinct, range 2019-08-20 .. 2019-11-19, format YYYY-MM-DD
      - expense_description (longtext): expense description; A textual description of what the money was spend for (confirmed by a person)
        observed: 32 rows, 0% empty, 12 distinct, range Alumni Glass .. Water, Veggie tray, supplies
      - expense_id (longtext): expense id; unique id of income (confirmed by a person)
        observed: 32 rows, 0% empty, 32 distinct, range rec017x6R3hQqkLAo .. recytertXPNtYtkC3
      - link_to_budget (longtext): link to budget; The unique identifier of the record in the Budget table that indicates the expected total expenditure for a given category and event.. Values: References the Budget table (confirmed by a person)
        observed: 32 rows, 0% empty, 24 distinct, range rec0QmEc3cSQFQ6V2 .. recZuCiQzCDAs4zDQ
      - link_to_member (longtext): link to member; The member who incurred the expense (confirmed by a person)
        observed: 32 rows, 0% empty, 3 distinct, range rec4BLdZHS2Blfp4v .. recro8T1MPMwRadVH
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
        synonyms: [total spend, total expenses, total cost, gross spending]
        desc: "Sum of all expense costs across the selected records."
      - id: average_expense_amount
        expr: "AVG(cost)"
        synonyms: [average expense, mean expense, average cost per expense]
        desc: "Average cost per expense record."
      - id: expense_count
        expr: "COUNT(expense_id)"
        synonyms: [number of expenses, transaction count, expense transactions]
        desc: "Number of individual expense records."
      - id: approved_expense_amount
        expr: "SUM(CASE WHEN approved = 'true' THEN cost ELSE 0 END)"
        synonyms: [approved spend, approved amount, reimbursable spend]
        desc: "Sum of costs for expenses flagged as approved ('true') for reimbursement or payment."
      - id: unapproved_expense_amount
        expr: "SUM(CASE WHEN approved IS NULL OR approved <> 'true' THEN cost ELSE 0 END)"
        synonyms: [pending expense amount, unapproved spend, unreviewed amount]
        desc: "Sum of costs for expenses whose approval flag is blank or not 'true'."
      - id: approval_rate
        expr: "CAST(SUM(CASE WHEN approved = 'true' THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(expense_id), 0)"
        synonyms: [approval percentage, percent approved, approval ratio]
        desc: "Share of expense records flagged as approved ('true') out of all expense records."
      - id: max_expense_amount
        expr: "MAX(cost)"
        synonyms: [largest expense, highest expense, max spend]
        desc: "Largest single expense cost in the selected records."
      - id: min_expense_amount
        expr: "MIN(cost)"
        synonyms: [smallest expense, lowest expense, min spend]
        desc: "Smallest single expense cost in the selected records."
      - id: budget_count
        expr: "COUNT(DISTINCT link_to_budget)"
        synonyms: [budgets used, funded budgets, active budgets]
        desc: "Number of distinct budgets that have at least one expense allocated to them."
      - id: member_count
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [spending members, distinct submitters, active spenders]
        desc: "Number of distinct members who incurred or submitted at least one expense."
      - id: spend_per_member
        expr: "CAST(SUM(cost) AS REAL) / NULLIF(COUNT(DISTINCT link_to_member), 0)"
        synonyms: [average spend per member, per-member spend, member spend average]
        desc: "Total expense amount divided by the number of distinct members who submitted expenses."
  - table_name: income
    name: "Club Revenue and Funding Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - amount (bigint) [unit: USD]: amount of funds. Values: the unit is dollar (confirmed by a person)
        observed: 36 rows, 0% empty, 4 distinct, range 50 .. 3000, unit USD
        values: '50' (33) = Income received of 50 units; most common amount; '200' (1) = Income received of 200 units; single occurrence; '3000' (1) = Income received of 3000 units; single occurrence; '1000' (1) = Income received of 1000 units; single occurrence
      - date_received (longtext): date received; the date that the fund received (confirmed by a person)
        observed: 36 rows, 0% empty, 29 distinct, range 2019-09-01 .. 2019-10-31, format YYYY-MM-DD
      - income_id (longtext): income id; A unique identifier for each record of income (confirmed by a person)
        observed: 36 rows, 0% empty, 36 distinct, range rec0s9ZrO15zhzUeE .. reczYkzM4iPYdi8rh
      - link_to_member (longtext): link to member (confirmed by a person)
        observed: 36 rows, 8.3% empty, 31 distinct
      - notes (longtext): A free-text value giving any needed details about the receipt of funds (confirmed by a person)
        observed: 36 rows, 91.7% empty, 3 distinct, range Ad revenue for use on flyers used to advertise upcoming even... .. Secured donations to help pay for speaker gifts.
      - source (longtext): A value indicating where the funds come from such as dues, or the annual university allocation (confirmed by a person)
        observed: 36 rows, 0% empty, 4 distinct, range Dues .. Sponsorship
        values: 'Dues' (33) = Membership fees paid by club members.; 'Fundraising' (1) = Money raised through club fundraising activities.; 'School Appropration' (1) = School-allocated funding; misspelled, meaning appropriation.; 'Sponsorship' (1) = Money contributed by an external sponsor.
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.income.link_to_member = student_club.member.member_id"
        cardinality: many_to_one
    measures:
      - id: amount
        expr: "SUM(amount)"
        synonyms: [income amount, value, total received]
        desc: "The monetary value of the income received."
      - id: total_income
        expr: "SUM(amount)"
        synonyms: [total revenue, income received, total receipts, gross income]
        desc: "Sum of all income amounts received in USD."
      - id: income_record_count
        expr: "COUNT(income_id)"
        synonyms: [number of income entries, income transactions, payment count]
        desc: "Number of income records."
      - id: average_income_amount
        expr: "AVG(amount)"
        synonyms: [average income, mean income, average payment]
        desc: "Average monetary value per income record in USD."
      - id: max_income_amount
        expr: "MAX(amount)"
        synonyms: [maximum income, largest single receipt, peak income]
        desc: "Highest single income amount received in USD."
      - id: min_income_amount
        expr: "MIN(amount)"
        synonyms: [minimum income, smallest single receipt]
        desc: "Lowest single income amount received in USD."
      - id: distinct_contributing_members
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [unique members paying, active contributors, distinct payers]
        desc: "Count of unique member references that have at least one income record."
      - id: dues_income
        expr: "SUM(CASE WHEN source = 'Dues' THEN amount ELSE 0 END)"
        synonyms: [membership fee income, member dues, dues revenue]
        desc: "Total income amount where the source is Dues, meaning membership fees paid by club members."
      - id: non_dues_income
        expr: "SUM(CASE WHEN source <> 'Dues' THEN amount ELSE 0 END)"
        synonyms: [external income, non-membership income, other income]
        desc: "Total income amount from sources other than Dues, including fundraising, sponsorship, and school appropriation."
      - id: dues_share_of_income
        expr: "CAST(SUM(CASE WHEN source = 'Dues' THEN amount ELSE 0 END) AS REAL) / NULLIF(SUM(amount), 0)"
        synonyms: [dues percentage, dues mix, membership fee share]
        desc: "Proportion of total income that comes from Dues. Returns a value between 0 and 1."
  - table_name: attendance
    name: "Student Club Event Attendance Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - link_to_event (longtext): link to event; The unique identifier of the event which was attended. Values: References the Event table (confirmed by a person)
        observed: 326 rows, 0% empty, 17 distinct, range rec2N69DMcrqN9PJC .. reczhS8wix6Kzbp9P
      - link_to_member (longtext): link to member; The unique identifier of the member who attended the event. Values: References the Member table (confirmed by a person)
        observed: 326 rows, 0% empty, 30 distinct, range rec280Sk7o31iG0Tx .. recZ4PkGERzl9ziHO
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
        synonyms: [total attendance, attendance count, check-ins, participation records]
        desc: "Total number of member-event attendance rows in the table."
      - id: distinct_members_attended
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [active members, unique attendees, members with attendance, engaged members]
        desc: "Number of unique members who attended at least one club event."
      - id: distinct_events_attended
        expr: "COUNT(DISTINCT link_to_event)"
        synonyms: [events held, events with turnout, active events]
        desc: "Number of unique events that have at least one attendance record."
      - id: avg_attendees_per_event
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT link_to_event), 0)"
        synonyms: [average turnout, event turnout rate, mean event attendance, average event size]
        desc: "Average number of attendance records per event, calculated as attendance records divided by distinct events with attendance."
      - id: avg_events_attended_per_member
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT link_to_member), 0)"
        synonyms: [average engagement per member, events per member, member engagement level, attendance frequency]
        desc: "Average number of attendance records per member, calculated as attendance records divided by distinct members who attended."
  - table_name: budget
    name: "Student Club Budget Tracker"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - amount (bigint): The amount budgeted for the specified category and event. Values: the unit is dollar commonsense evidence: some computation like: amount = spent + remaining (confirmed by a person)
        observed: 52 rows, 0% empty, 9 distinct, range 10 .. 350
        values: '150' (14) = Budget allocation or spending of 150 currency units; '75' (7) = Budget allocation or spending of 75 currency units; '20' (7) = Budget allocation or spending of 20 currency units; '25' (7) = Budget allocation or spending of 25 currency units; '10' (7) = Budget allocation or spending of 10 currency units; '55' (7) = Budget allocation or spending of 55 currency units; '300' (1) = Budget allocation or spending of 300 currency units; '350' (1) = Budget allocation or spending of 350 currency units; '155' (1) = Budget allocation or spending of 155 currency units
      - budget_id (longtext): budget id; A unique identifier for the budget entry (confirmed by a person)
        observed: 52 rows, 0% empty, 52 distinct, range rec0QmEc3cSQFQ6V2 .. recZuCiQzCDAs4zDQ
      - category (longtext): The area for which the amount is budgeted, such as, advertisement, food, parking (confirmed by a person)
        observed: 52 rows, 0% empty, 5 distinct, range Advertisement .. Speaker Gifts
        values: 'Food' (22) = Expenses for food and refreshments at club events; 'Advertisement' (15) = Expenses for promoting events and club activities; 'Speaker Gifts' (7) = Tokens of appreciation given to guest speakers; 'Parking' (7) = Parking fees paid for club events; 'Club T-Shirts' (1) = Purchases of club apparel or merchandise
      - event_status (longtext): event status; the status of the event. Values: Closed / Open/ Planning commonsense evidence:  Closed: It means that the event is closed. The spent and the remaining won't change anymore.  Open: It means that the event is already opened. The spent and the remaining will change with new expenses.  Planning: The event is not started yet but is planning. The spent and the remaining won't change at this stage. (confirmed by a person)
        observed: 52 rows, 0% empty, 3 distinct, range Closed .. Planning
        values: 'Open' (23) = Event is active and still accepting participants or spending; 'Closed' (22) = Event has ended and its budget is settled; 'Planning' (7) = Event is in preparation and not yet started
      - link_to_event (longtext): link to event; The unique identifier of the event to which the budget line applies.. Values: References the Event table (confirmed by a person)
        observed: 52 rows, 0% empty, 23 distinct, range rec0akZnLLpGUloLH .. reczhS8wix6Kzbp9P
      - remaining (double): A value calculated as the amount budgeted minus the amount spent. Values: the unit is dollar commonsense evidence: If the remaining < 0, it means that the cost has exceeded the budget. (confirmed by a person)
        observed: 52 rows, 0% empty, 22 distinct, range -24.25 .. 150
      - spent (double): The total amount spent in the budgeted category for an event.. Values: the unit is dollar. This is summarized from the Expense table (confirmed by a person)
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
        synonyms: [allocated amount, budget amount, total value]
        desc: "The total monetary amount allocated to the budget line item, stored as an integer value."
      - id: remaining
        expr: "SUM(remaining)"
        synonyms: [remaining balance, unspent amount, available funds]
        desc: "The portion of the budget that has not yet been spent."
      - id: spent
        expr: "SUM(spent)"
        synonyms: [amount spent, expenditure, actual spend]
        desc: "The portion of the budget that has been expended to date."
      - id: total_budget_amount
        expr: "SUM(amount)"
        synonyms: [total allocation, total budget, allocated funds]
        desc: "Sum of the allocated budget amounts across all budget line items."
      - id: total_spent
        expr: "SUM(spent)"
        synonyms: [total expenditure, actual spend, total expenses]
        desc: "Sum of the amounts expended to date across all budget line items."
      - id: total_remaining
        expr: "SUM(remaining)"
        synonyms: [remaining balance, unspent budget, available funds]
        desc: "Sum of the unspent budget balances across all budget line items. Negative values reduce the total."
      - id: budget_utilization_rate
        expr: "CAST(SUM(spent) AS REAL) / NULLIF(SUM(amount), 0)"
        synonyms: [spend ratio, budget consumption rate, percent of budget used]
        desc: "Share of the total allocated budget that has been spent. Returns NULL when the total budget is zero."
      - id: average_budget_amount
        expr: "AVG(amount)"
        synonyms: [mean allocation, average allocation per line]
        desc: "Average allocated amount per budget line item."
      - id: average_spent_per_line
        expr: "AVG(spent)"
        synonyms: [mean spend per line, average expenditure]
        desc: "Average amount spent per budget line item."
      - id: budget_line_count
        expr: "COUNT(budget_id)"
        synonyms: [number of budget lines, budget record count]
        desc: "Number of budget line item records."
      - id: event_count
        expr: "COUNT(DISTINCT link_to_event)"
        synonyms: [number of events, distinct events budgeted]
        desc: "Number of distinct events that have at least one budget line item."
      - id: overspent_line_count
        expr: "SUM(CASE WHEN remaining < 0 THEN 1 ELSE 0 END)"
        synonyms: [over-budget line count, lines over budget]
        desc: "Number of budget line items where the remaining balance is negative, meaning spending exceeded the budget."
      - id: overspent_amount
        expr: "SUM(CASE WHEN remaining < 0 THEN -remaining ELSE 0 END)"
        synonyms: [budget overrun, total overspend, over-budget amount]
        desc: "Total amount by which spending exceeded budget across line items with a negative remaining balance, reported as a positive value."
  - table_name: major
    name: "Student Academic Major Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - college (longtext): The name college that houses the department that offers the major (confirmed by a person)
        observed: 113 rows, 0% empty, 8 distinct, range College of Agriculture and Applied Sciences .. School of Business
        values: 'College of Agriculture and Applied Sciences' (36) = Academic unit for agriculture and applied science majors.; 'College of Humanities and Social Sciences' (24) = Academic unit for humanities and social science majors.; 'College of Education & Human Services' (13) = Academic unit for education and human services majors.; 'College of Science' (12) = Academic unit for natural and physical science majors.; 'College of Natural Resources' (9) = Academic unit for environmental and natural resource majors.; 'School of Business' (7) = Academic unit for business and management majors.; 'College of Engineering' (6) = Academic unit for engineering majors.; 'College of the Arts' (6) = Academic unit for fine and performing arts majors.
      - department (longtext): The name of the department that offers the major (confirmed by a person)
        observed: 113 rows, 0% empty, 47 distinct, range Aerospace Studies Program .. Wildland Resources Department
      - major_id (longtext): major id; A unique identifier for each major (confirmed by a person)
        observed: 113 rows, 0% empty, 113 distinct, range rec06DF6vZ1CyPKpc .. recZMGS3varqr5TOI
      - major_name (longtext): major name (confirmed by a person)
        observed: 113 rows, 0% empty, 113 distinct, range Accounting .. Wildlife Ecology and Management
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.major.major_id = student_club.member.link_to_major"
        cardinality: many_to_one
    measures:
      - id: major_count
        expr: "COUNT(*)"
        synonyms: [number of majors, total majors, program count]
        desc: "Number of academic majors in the reference list."
      - id: department_count
        expr: "COUNT(DISTINCT department)"
        synonyms: [distinct departments, number of departments]
        desc: "Number of distinct academic departments that administer at least one major."
      - id: college_count
        expr: "COUNT(DISTINCT college)"
        synonyms: [distinct colleges, number of colleges, number of schools]
        desc: "Number of distinct colleges or schools that offer at least one major."
      - id: avg_majors_per_department
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT department), 0)"
        synonyms: [majors per department, department program density]
        desc: "Average number of majors per distinct department, calculated as total majors divided by distinct departments."
      - id: avg_majors_per_college
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT college), 0)"
        synonyms: [majors per college, college program density]
        desc: "Average number of majors per distinct college or school, calculated as total majors divided by distinct colleges."
  - table_name: member
    name: "Student Club Membership Roster"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - email (longtext): member's email (confirmed by a person)
        observed: 33 rows, 0% empty, 33 distinct
      - first_name (longtext): first name; member's first name (confirmed by a person)
        observed: 33 rows, 0% empty, 33 distinct
      - last_name (longtext): last name; member's last name. Values: commonsense evidence: full name is first_name + last_name. e.g. A member's first name is Angela and last name is Sanders. Thus, his/her full name is Angela Sanders. (confirmed by a person)
        observed: 33 rows, 0% empty, 33 distinct
      - link_to_major (longtext): link to major; The unique identifier of the major of the member. References the Major table (confirmed by a person)
        observed: 33 rows, 3% empty, 26 distinct, range rec09LedkREyskCNv .. recxRBSgVYeSEGvyo
      - member_id (longtext): member id; unique id of member (confirmed by a person)
        observed: 33 rows, 0% empty, 33 distinct, range rec1x5zBFIqoOuPW8 .. recZN8afUWlE5fZHG
      - phone (longtext): The best telephone at which to contact the member (confirmed by a person)
        observed: 33 rows, 0% empty, 33 distinct
      - position (longtext): The position the member holds in the club (confirmed by a person)
        observed: 33 rows, 0% empty, 6 distinct, range Inactive .. Vice President
        values: 'Member' (26) = Regular club member with no leadership role; 'Inactive' (3) = Member currently not participating in club activities; 'President' (1) = Club president, top leadership role; 'Vice President' (1) = Second-in-command leader supporting the president; 'Treasurer' (1) = Officer responsible for club finances; 'Secretary' (1) = Officer responsible for club records and communications
      - t_shirt_size (longtext): The size of tee shirt that member wants when shirts are ordered. Values: commonsense evidence: usually the student ordered t-shirt with lager size has bigger body shape (confirmed by a person)
        observed: 33 rows, 0% empty, 4 distinct, range Large .. X-Large
        values: 'Large' (13) = Member prefers large-sized apparel; 'Medium' (10) = Member prefers medium-sized apparel; 'X-Large' (8) = Member prefers extra-large-sized apparel; 'Small' (2) = Member prefers small-sized apparel
      - zip (bigint): the zip code of the member's hometown (confirmed by a person)
        observed: 33 rows, 0% empty, 33 distinct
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
        expr: "COUNT(member_id)"
        synonyms: [member count, club headcount, total roster size, number of members]
        desc: "Count of all member records in the roster, including inactive members."
      - id: active_members
        expr: "SUM(CASE WHEN position <> 'Inactive' THEN 1 ELSE 0 END)"
        synonyms: [participating members, current active members, engaged members]
        desc: "Count of members whose position is not Inactive, meaning they are currently participating in club activities."
      - id: inactive_members
        expr: "SUM(CASE WHEN position = 'Inactive' THEN 1 ELSE 0 END)"
        synonyms: [non-participating members, dormant members, lapsed members]
        desc: "Count of members whose position is Inactive, meaning they are not currently participating in club activities."
      - id: inactive_member_rate
        expr: "CAST(SUM(CASE WHEN position = 'Inactive' THEN 1 ELSE 0 END) * 1.0 AS REAL) / NULLIF(COUNT(member_id), 0)"
        synonyms: [inactivity rate, percent inactive, dormancy rate]
        desc: "Share of all members whose position is Inactive, as a fraction of total members."
      - id: officer_count
        expr: "SUM(CASE WHEN position IN ('President', 'Vice President', 'Treasurer', 'Secretary') THEN 1 ELSE 0 END)"
        synonyms: [leadership headcount, officer headcount, board size]
        desc: "Count of members holding a leadership position: President, Vice President, Treasurer, or Secretary."
      - id: regular_member_count
        expr: "SUM(CASE WHEN position = 'Member' THEN 1 ELSE 0 END)"
        synonyms: [general member count, rank-and-file members, non-officer regular members]
        desc: "Count of members whose position is Member, meaning regular club members with no leadership role."
      - id: officer_share
        expr: "CAST(SUM(CASE WHEN position IN ('President', 'Vice President', 'Treasurer', 'Secretary') THEN 1 ELSE 0 END) * 1.0 AS REAL) / NULLIF(COUNT(member_id), 0)"
        synonyms: [leadership ratio, percent officers, officer percentage]
        desc: "Share of all members who hold a leadership position (President, Vice President, Treasurer, or Secretary)."
      - id: distinct_major_references
        expr: "COUNT(DISTINCT link_to_major)"
        synonyms: [distinct majors, number of majors, major diversity count]
        desc: "Count of distinct major or field-of-study reference values across members."
      - id: members_missing_major_reference
        expr: "SUM(CASE WHEN link_to_major IS NULL OR link_to_major = '' THEN 1 ELSE 0 END)"
        synonyms: [members without major, missing major count, incomplete major records]
        desc: "Count of members with an empty major or field-of-study reference."
      - id: distinct_zip_codes
        expr: "COUNT(DISTINCT zip)"
        synonyms: [geographic reach, number of ZIP codes, distinct postal codes]
        desc: "Count of distinct ZIP codes represented among members, a measure of geographic spread."
      - id: xlarge_shirt_orders
        expr: "SUM(CASE WHEN t_shirt_size = 'X-Large' THEN 1 ELSE 0 END)"
        synonyms: [extra-large shirt count, XL shirt demand, X-Large apparel demand]
        desc: "Count of members who prefer X-Large t-shirts, useful for merchandise sizing."
  - table_name: event
    name: "Student Club Event Register"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - event_date (longtext): event date; The date the event took place or is scheduled to take place. Values: e.g. 2020-03-10T12:00:00 (confirmed by a person)
        observed: 42 rows, 0% empty, 41 distinct, range 2019-09-01T07:00:00 .. 2020-05-05T12:00:00, format YYYY-MM-DD hh:mm:ss
      - event_id (longtext): event id; A unique identifier for the event (confirmed by a person)
        observed: 42 rows, 0% empty, 42 distinct, range rec0akZnLLpGUloLH .. reczhS8wix6Kzbp9P
      - event_name (longtext): event name (confirmed by a person)
        observed: 42 rows, 0% empty, 39 distinct, range April Meeting .. Yearly Wrap-up
      - location (longtext): Address where the event was held or is to be held or the name of such a location (confirmed by a person)
        observed: 42 rows, 14.3% empty, 12 distinct, range 100 W. Main Street .. Various locations
        values: 'MU 215' (19) = Campus room 215, likely in the Memorial Union; 'Campus Soccer/Lacrosse stadium' (3) = On-campus soccer and lacrosse sports venue; '900 E. Washington St.' (2) = Off-campus street address venue; 'Campus Football stadium' (2) = On-campus football sports venue; 'Conference Room BA 452' (2) = Campus conference room BA 452; '100 W. Main Street' (2) = Off-campus street address venue; 'Campus Common' (1) = Open outdoor campus gathering space; '258 S. Maple St.' (1) = Off-campus street address venue; 'Various locations' (1) = Multiple unspecified sites used for the event; '45 N. Smith St.' (1) = Off-campus street address venue; '1308 106th Ave.' (1) = Off-campus street address venue; 'Campus Baseball Stadium' (1) = On-campus baseball sports venue
      - notes (longtext): A free text field for any notes about the event (confirmed by a person)
        observed: 42 rows, 52.4% empty, 15 distinct, range All active members can vote for new officers between 4pm-8pm... .. Volunteer opportunity to sort donations for distribution.
      - status (longtext): One of three values indicating if the event is in planning, is opened, or is closed. Values: Open/ Closed/ Planning (confirmed by a person)
        observed: 42 rows, 0% empty, 3 distinct, range Closed .. Planning
        values: 'Closed' (18) = Event has concluded and is no longer active; 'Open' (13) = Event is active and accepting participation or activity; 'Planning' (11) = Event is being organized and has not yet occurred
      - type (longtext): The kind of event, such as game, social, election (confirmed by a person)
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
        desc: "Count of all event records in the catalog."
      - id: open_events
        expr: "SUM(CASE WHEN status = 'Open' THEN 1 ELSE 0 END)"
        synonyms: [active events, events accepting participation]
        desc: "Count of events currently active and accepting participation or activity (status = 'Open')."
      - id: planning_events
        expr: "SUM(CASE WHEN status = 'Planning' THEN 1 ELSE 0 END)"
        synonyms: [upcoming events in planning, events in preparation]
        desc: "Count of events being organized that have not yet occurred (status = 'Planning')."
      - id: closed_events
        expr: "SUM(CASE WHEN status = 'Closed' THEN 1 ELSE 0 END)"
        synonyms: [concluded events, completed events]
        desc: "Count of events that have concluded and are no longer active (status = 'Closed')."
      - id: open_event_rate
        expr: "CAST(SUM(CASE WHEN status = 'Open' THEN 1 ELSE 0 END) * 1.0 AS REAL) / NULLIF(COUNT(event_id), 0)"
        synonyms: [percent open events, active event share]
        desc: "Share of all events that are currently Open (status = 'Open')."
      - id: events_with_notes
        expr: "SUM(CASE WHEN NOT notes IS NULL AND TRIM(notes) <> '' THEN 1 ELSE 0 END)"
        synonyms: [events with comments, annotated events]
        desc: "Count of events that have a non-empty free-text note."
      - id: events_missing_location
        expr: "SUM(CASE WHEN location IS NULL OR TRIM(location) = '' THEN 1 ELSE 0 END)"
        synonyms: [events without venue, unknown location events]
        desc: "Count of events with no location recorded (null or blank)."
      - id: distinct_event_types
        expr: "COUNT(DISTINCT type)"
        synonyms: [type count, number of event categories]
        desc: "Number of different event types represented in the catalog."
      - id: distinct_locations
        expr: "COUNT(DISTINCT location)"
        synonyms: [venue count, number of venues used]
        desc: "Number of different location values used by events."
  - table_name: zip_code
    name: "ZIP Code Geographic Reference Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - city (longtext): The city to which the ZIP pertains (confirmed by a person)
        observed: 41,877 rows, 0% empty, 18,729 distinct, range Aaronsburg .. Zwolle
      - county (longtext): The county to which the ZIP pertains (confirmed by a person)
        observed: 41,877 rows, 0.2% empty, 1,973 distinct, range Abbeville County .. Ziebach County
      - short_state (longtext): short state; The abbreviation of the state to which the ZIP pertains (confirmed by a person)
        observed: 41,877 rows, 0% empty, 52 distinct, range AK .. WY
      - state (longtext): The name of the state to which the ZIP pertains (confirmed by a person)
        observed: 41,877 rows, 0% empty, 52 distinct, range Alabama .. Wyoming
      - type (longtext): The kind of ZIP code. Values: commonsense evidence: � Standard: the normal codes with which most people are familiar � PO Box: zip codes have post office boxes � Unique: zip codes that are assigned to individual organizations. (confirmed by a person)
        observed: 41,877 rows, 0% empty, 3 distinct, range PO Box .. Unique
        values: 'Standard' (29,973) = Regular ZIP code covering residential or business street delivery addresses; 'PO Box' (9,438) = ZIP code used only for post office box delivery; 'Unique' (2,466) = ZIP code assigned to a single organization or specific high-volume recipient
      - zip_code (bigint): zip code; The ZIP code itself. A five-digit number identifying a US post office. (confirmed by a person)
        observed: 41,877 rows, 0% empty, 41,877 distinct
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.zip_code.zip_code = student_club.member.zip"
        cardinality: many_to_one
    measures:
      - id: zip_code_record_count
        expr: "COUNT(*)"
        synonyms: [number of ZIP codes, record count, ZIP count]
        desc: "Total number of ZIP code reference records."
      - id: distinct_zip_code_count
        expr: "COUNT(DISTINCT zip_code)"
        synonyms: [unique ZIP codes, distinct postal codes, ZIP code cardinality]
        desc: "Number of unique ZIP codes in the reference table."
      - id: standard_zip_code_count
        expr: "COUNT(CASE WHEN type = 'Standard' THEN zip_code END)"
        synonyms: [street delivery ZIP codes, residential ZIP codes, standard ZIPs]
        desc: "Number of ZIP codes classified as Standard, covering residential or business street delivery addresses."
      - id: po_box_zip_code_count
        expr: "COUNT(CASE WHEN type = 'PO Box' THEN zip_code END)"
        synonyms: [PO Box ZIPs, post office box ZIP codes, mailbox ZIPs]
        desc: "Number of ZIP codes classified as PO Box, used only for post office box delivery."
      - id: unique_zip_code_count
        expr: "COUNT(CASE WHEN type = 'Unique' THEN zip_code END)"
        synonyms: [organization ZIP codes, high-volume recipient ZIPs, single-recipient ZIPs]
        desc: "Number of ZIP codes classified as Unique, assigned to a single organization or specific high-volume recipient."
