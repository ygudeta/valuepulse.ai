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
    dimensions:
      - id: approved
        type: physical
        column: "approved"
        column_in_sql: "approved"
        synonyms: [approval status, is approved, approval flag]
        role: SliceKey
      - id: expense_date_value
        type: derived
        logic: "STR_TO_DATE(expense_date, '%Y-%m-%d')"
        synonyms: [spend date, transaction date, incurred date]
        role: TimeIndex
      - id: expense_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(expense_date, '%Y-%m-%d'))"
        synonyms: [month, spend month, monthly period]
        role: SliceKey
      - id: expense_quarter
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(expense_date, '%Y-%m-%d'))) || '-Q' || QUARTER(STR_TO_DATE(expense_date, '%Y-%m-%d'))"
        synonyms: [quarter, fiscal quarter, spend quarter]
        role: SliceKey
      - id: approval_status
        type: derived
        logic: "CASE WHEN approved = 'true' THEN 'Approved' ELSE 'Not Recorded' END"
        synonyms: [approval flag, reimbursement status, payment approval]
        role: SliceKey
      - id: expense_description
        type: physical
        column: "expense_description"
        column_in_sql: "expense_description"
        synonyms: [expense purpose, expense details, spend description, item description]
        role: SliceKey
      - id: cost_band
        type: derived
        logic: "CASE WHEN cost < 50 THEN 'Under 50' WHEN cost < 100 THEN '50 to 99.99' WHEN cost < 200 THEN '100 to 199.99' ELSE '200 and above' END"
        synonyms: [spend band, expense size, amount range, cost tier]
        role: SliceKey
      - id: member_reference
        type: derived
        logic: "link_to_member"
        synonyms: [submitter, member id, spender, incurred by]
        role: SliceKey
      - id: budget_reference
        type: derived
        logic: "link_to_budget"
        synonyms: [budget id, budget line, charged budget, funding source]
        role: SliceKey
    measures:
      - id: cost
        expr: "SUM(cost)"
        synonyms: [expense amount, amount spent, expense value]
        desc: "The monetary amount of the expense."
      - id: total_expense_amount
        expr: "SUM(cost)"
        synonyms: [total spend, total cost, total expenses, gross spend]
        desc: "Sum of the cost of all expense records."
      - id: expense_count
        expr: "COUNT(expense_id)"
        synonyms: [number of expenses, transaction count, expense records]
        desc: "Number of individual expense records."
      - id: average_expense_amount
        expr: "AVG(cost)"
        synonyms: [average spend, mean expense, average cost per expense]
        desc: "Average cost per expense record."
      - id: largest_expense_amount
        expr: "MAX(cost)"
        synonyms: [maximum expense, max spend, highest expense]
        desc: "Highest single expense cost in the selected scope."
      - id: smallest_expense_amount
        expr: "MIN(cost)"
        synonyms: [minimum expense, min spend, lowest expense]
        desc: "Lowest single expense cost in the selected scope."
      - id: approved_expense_amount
        expr: "SUM(CASE WHEN approved = 'true' THEN cost ELSE 0 END)"
        synonyms: [approved spend, approved amount, reimbursable total]
        desc: "Sum of cost for expenses flagged as approved ('true') for reimbursement or payment."
      - id: approved_expense_count
        expr: "COUNT(CASE WHEN approved = 'true' THEN expense_id END)"
        synonyms: [approved expenses, number of approved expenses]
        desc: "Number of expense records flagged as approved ('true')."
      - id: distinct_member_count
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [members with expenses, unique submitters, active spenders]
        desc: "Number of unique members who incurred or submitted expenses."
      - id: distinct_budget_count
        expr: "COUNT(DISTINCT link_to_budget)"
        synonyms: [budgets used, budget lines charged, unique budgets]
        desc: "Number of unique budget records that expenses are charged against."
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.expense.link_to_member = student_club.member.member_id"
        cardinality: many_to_one
      - target_table: budget
        condition: "LEFT JOIN student_club.budget ON student_club.expense.link_to_budget = student_club.budget.budget_id"
        cardinality: many_to_one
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
    dimensions:
      - id: source
        type: physical
        column: "source"
        column_in_sql: "source"
        synonyms: [income source, payer, origin]
        role: SliceKey
      - id: income_source
        type: derived
        logic: "CASE WHEN source = 'School Appropration' THEN 'School Appropriation' ELSE source END"
        synonyms: [income type, funding source, income category, revenue source]
        role: SliceKey
      - id: income_source_group
        type: derived
        logic: "CASE WHEN source = 'Dues' THEN 'Member Dues' ELSE 'Other Funding' END"
        synonyms: [dues vs other, funding type, income group]
        role: SliceKey
      - id: income_date
        type: derived
        logic: "STR_TO_DATE(date_received, '%Y-%m-%d')"
        synonyms: [received date, receipt date, payment date]
        role: TimeIndex
      - id: income_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(date_received, '%Y-%m-%d'))"
        synonyms: [month received, income period, monthly bucket, reporting month]
        role: SliceKey
      - id: amount_band
        type: derived
        logic: "CASE WHEN amount < 100 THEN 'Under 100' WHEN amount < 1000 THEN '100 to 999' ELSE '1000 and Above' END"
        synonyms: [amount range, income size, payment tier]
        role: SliceKey
      - id: has_member_link
        type: derived
        logic: "CASE WHEN link_to_member IS NULL OR link_to_member = '' THEN 'Unlinked' ELSE 'Linked' END"
        synonyms: [member linked flag, attributed to member, member attribution]
        role: SliceKey
      - id: has_notes
        type: derived
        logic: "CASE WHEN notes IS NULL OR notes = '' THEN 'No Note' ELSE 'Has Note' END"
        synonyms: [has comment, annotated income, note flag]
        role: SliceKey
    measures:
      - id: amount
        expr: "SUM(amount)"
        synonyms: [income amount, value, received sum]
        desc: "The monetary value of the income received."
      - id: total_income
        expr: "SUM(amount)"
        synonyms: [total revenue, gross income, total receipts, income total]
        desc: "Sum of all income amounts received across the selected records."
      - id: income_record_count
        expr: "COUNT(income_id)"
        synonyms: [number of income entries, transaction count, income entries]
        desc: "Number of income records (transactions) in the selected records."
      - id: average_income_amount
        expr: "AVG(amount)"
        synonyms: [average income, mean income, avg payment amount]
        desc: "Mean income amount per income record."
      - id: max_income_amount
        expr: "MAX(amount)"
        synonyms: [maximum income, largest receipt, peak income amount]
        desc: "Largest single income amount received."
      - id: min_income_amount
        expr: "MIN(amount)"
        synonyms: [minimum income, smallest receipt, lowest income amount]
        desc: "Smallest single income amount received."
      - id: contributing_member_count
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [distinct members, paying members, unique contributors]
        desc: "Number of distinct member references that have at least one linked income record."
      - id: dues_income
        expr: "SUM(CASE WHEN source = 'Dues' THEN amount ELSE 0 END)"
        synonyms: [membership fee income, member dues total, dues revenue]
        desc: "Total income from records whose source is Dues (membership fees paid by club members)."
      - id: non_dues_income
        expr: "SUM(CASE WHEN source <> 'Dues' THEN amount ELSE 0 END)"
        synonyms: [other income, external funding, non-membership income]
        desc: "Total income from all sources other than Dues, such as fundraising, sponsorship, and school appropriation."
      - id: dues_share_percentage
        expr: "CAST(SUM(CASE WHEN source = 'Dues' THEN amount ELSE 0 END) * 100.0 AS REAL) / NULLIF(SUM(amount), 0)"
        synonyms: [dues mix, dues percent of income, membership income share]
        desc: "Dues income as a percentage of total income."
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.income.link_to_member = student_club.member.member_id"
        cardinality: many_to_one
  - table_name: attendance
    name: "Student Club Event Attendance Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - link_to_event (longtext): link to event; The unique identifier of the event which was attended. Values: References the Event table (confirmed by a person)
        observed: 326 rows, 0% empty, 17 distinct, range rec2N69DMcrqN9PJC .. reczhS8wix6Kzbp9P
      - link_to_member (longtext): link to member; The unique identifier of the member who attended the event. Values: References the Member table (confirmed by a person)
        observed: 326 rows, 0% empty, 30 distinct, range rec280Sk7o31iG0Tx .. recZ4PkGERzl9ziHO
    dimensions:
      - id: member_reference
        type: derived
        logic: "link_to_member"
        synonyms: [member ID, member key, member link]
        role: SliceKey
      - id: event_reference
        type: derived
        logic: "link_to_event"
        synonyms: [event ID, event key, event link]
        role: SliceKey
    measures:
      - id: total_attendance_records
        expr: "COUNT(*)"
        synonyms: [attendance count, total check-ins, attendance entries]
        desc: "Count of attendance rows, where each row is one member's attendance at one event."
      - id: distinct_members_attended
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [active members, unique attendees, members with attendance]
        desc: "Number of unique members who have at least one attendance record."
      - id: distinct_events_attended
        expr: "COUNT(DISTINCT link_to_event)"
        synonyms: [events with attendance, unique events, events held]
        desc: "Number of unique events that have at least one attendance record."
      - id: avg_attendees_per_event
        expr: "CAST(COUNT(*) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT link_to_event), 0)"
        synonyms: [average event turnout, mean event attendance, avg attendance per event]
        desc: "Average number of attendance records per event, computed as total attendance records divided by distinct events."
      - id: avg_events_per_member
        expr: "CAST(COUNT(*) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT link_to_member), 0)"
        synonyms: [average member engagement, events per member, attendance frequency per member]
        desc: "Average number of attendance records per member, computed as total attendance records divided by distinct members."
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.attendance.link_to_member = student_club.member.member_id"
        cardinality: many_to_one
      - target_table: event
        condition: "LEFT JOIN student_club.event ON student_club.attendance.link_to_event = student_club.event.event_id"
        cardinality: many_to_one
  - table_name: budget
    name: "Student Club Budget Tracker"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - amount (bigint) [unit: currency units]: The amount budgeted for the specified category and event. Values: the unit is dollar commonsense evidence: some computation like: amount = spent + remaining (confirmed by a person)
        observed: 52 rows, 0% empty, 9 distinct, range 10 .. 350, unit currency units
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
      - remaining (double) [unit: currency units]: A value calculated as the amount budgeted minus the amount spent. Values: the unit is dollar commonsense evidence: If the remaining < 0, it means that the cost has exceeded the budget. (confirmed by a person)
        observed: 52 rows, 0% empty, 22 distinct, range -24.25 .. 150, unit currency units
      - spent (double) [unit: currency units]: The total amount spent in the budgeted category for an event.. Values: the unit is dollar. This is summarized from the Expense table (confirmed by a person)
        observed: 52 rows, 0% empty, 17 distinct, range 0 .. 327.07, unit currency units
    dimensions:
      - id: event_status
        type: physical
        column: "event_status"
        column_in_sql: "event_status"
        synonyms: [event state, status, event stage]
        role: SliceKey
      - id: category
        type: physical
        column: "category"
        column_in_sql: "category"
        synonyms: [type, classification, budget category]
        role: SliceKey
      - id: budget_health_status
        type: derived
        logic: "CASE WHEN remaining < 0 THEN 'Over Budget' ELSE 'Within Budget' END"
        synonyms: [budget status, overspend flag, balance status]
        role: SliceKey
    measures:
      - id: amount
        expr: "SUM(amount)"
        synonyms: [value, total amount, transaction amount]
        desc: "The monetary value of the budget transaction or allocation, stored as an integer."
      - id: remaining
        expr: "SUM(remaining)"
        synonyms: [remaining balance, unspent amount, available budget]
        desc: "The portion of the budget that has not yet been spent."
      - id: spent
        expr: "SUM(spent)"
        synonyms: [expenditure, amount spent, consumed budget]
        desc: "The amount of the budget that has been consumed to date."
      - id: total_allocated_amount
        expr: "SUM(amount)"
        synonyms: [total budget, total allocation, allocated funds]
        desc: "Sum of the amount values across all budget records."
      - id: total_spent
        expr: "SUM(spent)"
        synonyms: [total expenditure, total spending, amount consumed]
        desc: "Sum of the spent values, representing the budget consumed to date."
      - id: total_remaining
        expr: "SUM(remaining)"
        synonyms: [remaining funds, unspent balance, available budget]
        desc: "Sum of the remaining values, representing budget not yet spent. Negative values indicate overspending."
      - id: budget_utilization_rate
        expr: "CAST(SUM(spent) AS REAL) / NULLIF(SUM(amount), 0)"
        synonyms: [budget usage, spend ratio, percent of budget used]
        desc: "Share of the allocated amount that has been spent, calculated as total spent divided by total allocated amount."
      - id: average_spent_per_record
        expr: "AVG(spent)"
        synonyms: [average spend, mean expenditure per item]
        desc: "Average spent value per budget record."
      - id: budget_record_count
        expr: "COUNT(budget_id)"
        synonyms: [number of budget items, record count, budget line count]
        desc: "Number of budget records."
      - id: distinct_event_count
        expr: "COUNT(DISTINCT link_to_event)"
        synonyms: [event count, number of events, linked events]
        desc: "Number of distinct events linked to budget records."
      - id: over_budget_record_count
        expr: "SUM(CASE WHEN remaining < 0 THEN 1 ELSE 0 END)"
        synonyms: [overspent records, budget overruns, negative balance count]
        desc: "Number of budget records where remaining is negative, indicating spending exceeded the budget."
    joins:
      - target_table: expense
        condition: "LEFT JOIN student_club.expense ON student_club.budget.budget_id = student_club.expense.link_to_budget"
        cardinality: many_to_one
      - target_table: event
        condition: "LEFT JOIN student_club.event ON student_club.budget.link_to_event = student_club.event.event_id"
        cardinality: many_to_one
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
    dimensions:
      - id: college
        type: physical
        column: "college"
        column_in_sql: "college"
        synonyms: [school, academic college, faculty]
        role: SliceKey
      - id: department
        type: physical
        column: "department"
        column_in_sql: "department"
        synonyms: [academic department, division, unit]
        role: SliceKey
      - id: major_name
        type: physical
        column: "major_name"
        column_in_sql: "major_name"
        synonyms: [program name, field of study, degree program]
        role: SliceKey
      - id: college_name
        type: derived
        logic: "college"
        synonyms: [college, school, academic college, college or school]
        role: SliceKey
      - id: department_name
        type: derived
        logic: "department"
        synonyms: [department, academic department, dept]
        role: SliceKey
      - id: major_name_label
        type: derived
        logic: "major_name"
        synonyms: [major, field of study, program name, discipline]
        role: SliceKey
      - id: college_department_path
        type: derived
        logic: "college || ' > ' || department"
        synonyms: [college department hierarchy, org path, college-dept]
        role: SliceKey
    measures:
      - id: total_majors
        expr: "COUNT(major_id)"
        synonyms: [major count, number of majors, total programs]
        desc: "Count of academic major records in the reference list."
      - id: distinct_colleges
        expr: "COUNT(DISTINCT college)"
        synonyms: [college count, number of colleges, unique colleges]
        desc: "Number of distinct colleges or schools that offer majors in the list."
      - id: distinct_departments
        expr: "COUNT(DISTINCT department)"
        synonyms: [department count, number of departments, unique departments]
        desc: "Number of distinct academic departments that house majors in the list."
      - id: agriculture_applied_sciences_majors
        expr: "SUM(CASE WHEN college = 'College of Agriculture and Applied Sciences' THEN 1 ELSE 0 END)"
        synonyms: [agriculture majors, CAAS majors, agri-applied science majors]
        desc: "Count of majors housed in the College of Agriculture and Applied Sciences, the largest college by major count."
      - id: avg_majors_per_department
        expr: "CAST(COUNT(major_id) AS REAL) / NULLIF(COUNT(DISTINCT department), 0)"
        synonyms: [majors per department, department major density, avg programs per department]
        desc: "Average number of majors per distinct department, calculated as total majors divided by distinct departments."
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.major.major_id = student_club.member.link_to_major"
        cardinality: many_to_one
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
    dimensions:
      - id: zip
        type: physical
        column: "zip"
        column_in_sql: "zip"
        synonyms: [postal code, ZIP, zip code]
        role: MeasureCandidate
      - id: t_shirt_size
        type: physical
        column: "t_shirt_size"
        column_in_sql: "t_shirt_size"
        synonyms: [shirt size, apparel size, clothing size]
        role: SliceKey
      - id: member_position
        type: derived
        logic: "position"
        synonyms: [role, job title, club position, member role]
        role: SliceKey
      - id: position_group
        type: derived
        logic: "CASE WHEN position IN ('President', 'Vice President', 'Treasurer', 'Secretary') THEN 'Officer' WHEN position = 'Member' THEN 'Regular Member' WHEN position = 'Inactive' THEN 'Inactive' ELSE 'Other' END"
        synonyms: [role category, leadership group, member tier]
        role: SliceKey
      - id: membership_status
        type: derived
        logic: "CASE WHEN position = 'Inactive' THEN 'Inactive' ELSE 'Active' END"
        synonyms: [active status, engagement status, participation status]
        role: SliceKey
      - id: has_major_link
        type: derived
        logic: "CASE WHEN link_to_major IS NULL OR link_to_major = '' THEN 'No' ELSE 'Yes' END"
        synonyms: [major declared flag, program linked, major recorded]
        role: SliceKey
      - id: zip_code
        type: derived
        logic: "zip"
        synonyms: [postal code, zip, member location]
        role: MeasureCandidate
    measures:
      - id: total_members
        expr: "COUNT(DISTINCT member_id)"
        synonyms: [member count, total roster size, number of members]
        desc: "Count of distinct club members in the roster, including inactive members."
      - id: active_members
        expr: "COUNT(DISTINCT CASE WHEN position <> 'Inactive' THEN member_id END)"
        synonyms: [current active members, participating members, active membership]
        desc: "Count of members whose position is not 'Inactive', meaning they are currently participating in club activities."
      - id: inactive_members
        expr: "COUNT(DISTINCT CASE WHEN position = 'Inactive' THEN member_id END)"
        synonyms: [non-participating members, lapsed members, dormant members]
        desc: "Count of members whose position is 'Inactive', meaning they are not currently participating in club activities."
      - id: active_member_rate
        expr: "CAST(COUNT(DISTINCT CASE WHEN position <> 'Inactive' THEN member_id END) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT member_id), 0)"
        synonyms: [engagement rate, active percentage, retention proxy]
        desc: "Share of all members who are active (position is not 'Inactive'), as a ratio between 0 and 1."
      - id: officer_count
        expr: "COUNT(DISTINCT CASE WHEN position IN ('President', 'Vice President', 'Treasurer', 'Secretary') THEN member_id END)"
        synonyms: [leadership count, number of officers, club officers]
        desc: "Count of members holding a leadership role: President, Vice President, Treasurer, or Secretary."
      - id: regular_member_count
        expr: "COUNT(DISTINCT CASE WHEN position = 'Member' THEN member_id END)"
        synonyms: [general members, non-officer members, rank-and-file members]
        desc: "Count of members with the position 'Member', meaning regular members with no leadership role."
      - id: members_with_major_link
        expr: "COUNT(DISTINCT CASE WHEN NOT link_to_major IS NULL AND link_to_major <> '' THEN member_id END)"
        synonyms: [members with a declared major, members linked to a program]
        desc: "Count of members whose record includes a non-empty link to a major or academic program."
      - id: distinct_major_links
        expr: "COUNT(DISTINCT link_to_major)"
        synonyms: [number of majors represented, distinct programs, major count]
        desc: "Count of distinct major or program link values across member records."
      - id: avg_members_per_major
        expr: "CAST(COUNT(DISTINCT member_id) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT link_to_major), 0)"
        synonyms: [members per program, major concentration, average major size]
        desc: "Average number of distinct members per distinct major or program link."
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
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, current stage, event status]
        role: SliceKey
      - id: location
        type: physical
        column: "location"
        column_in_sql: "location"
        synonyms: [place, venue, geographic area]
        role: SliceKey
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [category, event type, classification]
        role: SliceKey
      - id: event_name
        type: physical
        column: "event_name"
        column_in_sql: "event_name"
        synonyms: [event label, activity name, action name]
        role: SliceKey
      - id: event_status
        type: derived
        logic: "status"
        synonyms: [lifecycle stage, event state, processing status]
        role: SliceKey
      - id: event_type
        type: derived
        logic: "type"
        synonyms: [event category, event classification, activity type]
        role: SliceKey
      - id: event_location
        type: derived
        logic: "location"
        synonyms: [venue, place, meeting location]
        role: SliceKey
      - id: venue_category
        type: derived
        logic: "CASE WHEN location IS NULL OR TRIM(location) = '' THEN 'Unspecified' WHEN location LIKE 'Campus%' OR location IN ('MU 215', 'Conference Room BA 452') THEN 'On-Campus' WHEN location REGEXP '^[0-9]' THEN 'Off-Campus Address' ELSE 'Other' END"
        synonyms: [location group, campus vs off-campus, venue type]
        role: SliceKey
      - id: event_date_value
        type: derived
        logic: "STR_TO_DATE(SUBSTRING(event_date, 1, 10), '%Y-%m-%d')"
        synonyms: [date of event, event day, calendar date]
        role: TimeIndex
      - id: event_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(SUBSTRING(event_date, 1, 10), '%Y-%m-%d'))"
        synonyms: [month, event period, monthly bucket]
        role: SliceKey
      - id: event_quarter
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(SUBSTRING(event_date, 1, 10), '%Y-%m-%d'))) || '-Q' || QUARTER(STR_TO_DATE(SUBSTRING(event_date, 1, 10), '%Y-%m-%d'))"
        synonyms: [quarter, calendar quarter, event period]
        role: SliceKey
      - id: has_notes
        type: derived
        logic: "CASE WHEN notes IS NULL OR TRIM(notes) = '' THEN 'No Notes' ELSE 'Has Notes' END"
        synonyms: [documentation flag, has remarks, annotated flag]
        role: SliceKey
    measures:
      - id: total_events
        expr: "COUNT(DISTINCT event_id)"
        synonyms: [event count, number of events, event volume, total event records]
        desc: "Count of distinct event records in the catalog."
      - id: distinct_event_names
        expr: "COUNT(DISTINCT event_name)"
        synonyms: [unique event titles, number of event names]
        desc: "Count of unique event name labels, showing how many different event titles are used."
      - id: open_event_count
        expr: "SUM(CASE WHEN status = 'Open' THEN 1 ELSE 0 END)"
        synonyms: [active events, events accepting participation]
        desc: "Number of events with status 'Open', meaning active and accepting participation or activity."
      - id: planning_event_count
        expr: "SUM(CASE WHEN status = 'Planning' THEN 1 ELSE 0 END)"
        synonyms: [upcoming event pipeline, events being organized]
        desc: "Number of events with status 'Planning', meaning being organized and not yet occurred."
      - id: closed_event_count
        expr: "SUM(CASE WHEN status = 'Closed' THEN 1 ELSE 0 END)"
        synonyms: [concluded events, completed events, past events]
        desc: "Number of events with status 'Closed', meaning concluded and no longer active."
      - id: closed_event_rate
        expr: "CAST(COUNT(CASE WHEN status = 'Closed' THEN event_id END) AS REAL) / NULLIF(COUNT(DISTINCT event_id), 0)"
        synonyms: [percent closed, completion rate, share of concluded events]
        desc: "Share of all events whose status is 'Closed'."
      - id: meeting_event_count
        expr: "SUM(CASE WHEN type = 'Meeting' THEN 1 ELSE 0 END)"
        synonyms: [club meetings, member gatherings]
        desc: "Number of events of type 'Meeting', covering regular club business or member gatherings."
      - id: game_event_count
        expr: "SUM(CASE WHEN type = 'Game' THEN 1 ELSE 0 END)"
        synonyms: [sporting events, matches]
        desc: "Number of events of type 'Game', meaning sporting competitions or matches."
      - id: community_service_event_count
        expr: "SUM(CASE WHEN type = 'Community Service' THEN 1 ELSE 0 END)"
        synonyms: [volunteer events, service events]
        desc: "Number of events of type 'Community Service', meaning volunteer activities benefiting the local community."
      - id: events_with_notes
        expr: "COUNT(CASE WHEN NOT notes IS NULL AND TRIM(notes) <> '' THEN event_id END)"
        synonyms: [events with remarks, annotated events, documented events]
        desc: "Number of events that have a non-blank free-text note."
      - id: events_missing_location
        expr: "SUM(CASE WHEN location IS NULL OR TRIM(location) = '' THEN 1 ELSE 0 END)"
        synonyms: [events without venue, unlocated events, missing venue count]
        desc: "Number of events with a blank or null location value."
      - id: distinct_locations
        expr: "COUNT(DISTINCT CASE WHEN TRIM(location) <> '' THEN location END)"
        synonyms: [unique venues, number of locations used]
        desc: "Count of unique non-blank location values used by events."
      - id: active_event_days
        expr: "COUNT(DISTINCT SUBSTRING(event_date, 1, 10))"
        synonyms: [event days, unique event dates, days with activity]
        desc: "Count of distinct calendar dates on which at least one event occurred, based on the date portion of event_date."
    joins:
      - target_table: attendance
        condition: "LEFT JOIN student_club.attendance ON student_club.event.event_id = student_club.attendance.link_to_event"
        cardinality: many_to_one
      - target_table: budget
        condition: "LEFT JOIN student_club.budget ON student_club.event.event_id = student_club.budget.link_to_event"
        cardinality: many_to_one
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
    dimensions:
      - id: short_state
        type: physical
        column: "short_state"
        column_in_sql: "short_state"
        synonyms: [state abbreviation, state code, postal state code]
        role: SliceKey
      - id: state
        type: physical
        column: "state"
        column_in_sql: "state"
        synonyms: [state name, province, region]
        role: SliceKey
      - id: county
        type: physical
        column: "county"
        column_in_sql: "county"
        synonyms: [county name, parish, district]
        role: SliceKey
      - id: city
        type: physical
        column: "city"
        column_in_sql: "city"
        synonyms: [city name, municipality, town]
        role: SliceKey
      - id: zip_code
        type: physical
        column: "zip_code"
        column_in_sql: "zip_code"
        synonyms: [postal code, ZIP, postcode]
        role: MeasureCandidate
      - id: state_code
        type: derived
        logic: "short_state"
        synonyms: [state abbreviation, state code, postal state code]
        role: SliceKey
      - id: state_name
        type: derived
        logic: "state"
        synonyms: [state, state full name, province]
        role: SliceKey
      - id: county_name
        type: derived
        logic: "COALESCE(NULLIF(county, ''), 'Unknown')"
        synonyms: [county, administrative subdivision, county area]
        role: SliceKey
      - id: city_name
        type: derived
        logic: "city"
        synonyms: [city, municipality, town]
        role: SliceKey
      - id: zip_type
        type: derived
        logic: "type"
        synonyms: [ZIP category, delivery type, ZIP classification, postal type]
        role: SliceKey
      - id: zip_code_5digit
        type: derived
        logic: "LPAD(CAST(zip_code AS TEXT), 5, '0')"
        synonyms: [ZIP, postal code, zip]
        role: SliceKey
      - id: zip_prefix_3digit
        type: derived
        logic: "LEFT(LPAD(CAST(zip_code AS TEXT), 5, '0'), 3)"
        synonyms: [ZIP prefix, sectional center, ZIP3, 3-digit ZIP area]
        role: SliceKey
    measures:
      - id: zip_code_count
        expr: "COUNT(zip_code)"
        synonyms: [number of ZIP codes, zip total, ZIP records]
        desc: "Number of ZIP code records in the reference table."
      - id: state_count
        expr: "COUNT(DISTINCT state)"
        synonyms: [distinct states, states covered, state coverage]
        desc: "Number of distinct states covered by the ZIP code reference data."
      - id: county_count
        expr: "COUNT(DISTINCT county)"
        synonyms: [distinct counties, county coverage, number of counties]
        desc: "Number of distinct counties covered by the ZIP code reference data, excluding empty values."
      - id: city_count
        expr: "COUNT(DISTINCT city)"
        synonyms: [distinct cities, city coverage, number of cities, municipality count]
        desc: "Number of distinct cities or municipalities covered by the ZIP code reference data."
      - id: standard_zip_count
        expr: "COUNT(CASE WHEN type = 'Standard' THEN zip_code END)"
        synonyms: [street delivery ZIP count, residential and business ZIP count, standard ZIPs]
        desc: "Number of ZIP codes of type Standard, which cover residential or business street delivery addresses."
      - id: po_box_zip_count
        expr: "COUNT(CASE WHEN type = 'PO Box' THEN zip_code END)"
        synonyms: [PO Box ZIPs, post office box ZIP count, P.O. box ZIP count]
        desc: "Number of ZIP codes of type PO Box, which are used only for post office box delivery."
      - id: unique_zip_count
        expr: "COUNT(CASE WHEN type = 'Unique' THEN zip_code END)"
        synonyms: [single organization ZIP count, high-volume recipient ZIPs, unique ZIPs]
        desc: "Number of ZIP codes of type Unique, which are assigned to a single organization or specific high-volume recipient."
      - id: po_box_zip_share
        expr: "CAST(COUNT(CASE WHEN type = 'PO Box' THEN zip_code END) AS REAL) / NULLIF(COUNT(zip_code), 0)"
        synonyms: [PO Box percentage, share of PO Box ZIPs, PO Box ratio]
        desc: "Proportion of all ZIP codes that are of type PO Box."
      - id: missing_county_count
        expr: "SUM(CASE WHEN county IS NULL OR county = '' THEN 1 ELSE 0 END)"
        synonyms: [empty county count, county data gaps, unassigned county records]
        desc: "Number of ZIP code records with an empty county value, used as a data quality check on geographic grouping."
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.zip_code.zip_code = student_club.member.zip"
        cardinality: many_to_one
