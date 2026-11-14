semantic_models:
  - table_name: expense
    name: "Student Club Expense Records"
    type: Physical Table
    measures:
      - id: cost
        expr: "SUM(cost)"
        synonyms: [expense amount, amount spent, expense value]
        desc: "The monetary amount of the expense."
      - id: total_expense_cost
        expr: "SUM(cost)"
        synonyms: [total spend, total expenses, total cost, overall spending]
        desc: "Sum of all expense amounts, representing total club spending across all records."
      - id: average_expense_cost
        expr: "AVG(cost)"
        synonyms: [average spend, mean expense, avg expense amount]
        desc: "Mean monetary value per expense record."
      - id: expense_count
        expr: "COUNT(expense_id)"
        synonyms: [number of expenses, transaction count, expense volume]
        desc: "Number of individual expense records."
      - id: max_expense_cost
        expr: "MAX(cost)"
        synonyms: [highest expense, largest expense, peak expense]
        desc: "Largest single expense amount recorded."
      - id: min_expense_cost
        expr: "MIN(cost)"
        synonyms: [lowest expense, smallest expense]
        desc: "Smallest single expense amount recorded."
      - id: approved_expense_cost
        expr: "SUM(CASE WHEN LOWER(TRIM(approved)) IN ('true', 'yes', 'y', '1') THEN cost ELSE 0 END)"
        synonyms: [approved spend, approved amount, authorized spend]
        desc: "Total cost of expenses flagged as approved for reimbursement or payment."
      - id: unapproved_expense_cost
        expr: "SUM(CASE WHEN LOWER(TRIM(approved)) IN ('false', 'no', 'n', '0') THEN cost ELSE 0 END)"
        synonyms: [pending spend, non-approved amount, unapproved spend]
        desc: "Total cost of expenses explicitly flagged as not approved."
      - id: expense_approval_rate
        expr: "CAST(COUNT(CASE WHEN LOWER(TRIM(approved)) IN ('true', 'yes', 'y', '1') THEN 1 END) AS REAL) / NULLIF(COUNT(expense_id), 0)"
        synonyms: [approval ratio, percent approved, approval percentage]
        desc: "Share of expense records that are approved, as a proportion of all expense records."
      - id: distinct_budgets_used
        expr: "COUNT(DISTINCT link_to_budget)"
        synonyms: [budgets charged, active budget count, budget lines used]
        desc: "Number of unique budget records that expenses are charged against."
      - id: distinct_submitting_members
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [active spenders, unique members with expenses, member count]
        desc: "Number of unique members who incurred or submitted at least one expense."
    dimensions:
      - id: approved
        type: physical
        column: "approved"
        column_in_sql: "approved"
        synonyms: [approval status, is approved, approval flag]
        role: SliceKey
      - id: expense_id
        type: physical
        column: "expense_id"
        column_in_sql: "expense_id"
        synonyms: [expense number, expense key, transaction ID]
        role: SliceKey
      - id: budget_id
        type: derived
        logic: "link_to_budget"
        synonyms: [budget reference, budget code, charged budget]
        role: SliceKey
      - id: member_id
        type: derived
        logic: "link_to_member"
        synonyms: [submitter, spender, member reference]
        role: SliceKey
      - id: approval_status
        type: derived
        logic: "CASE WHEN LOWER(TRIM(approved)) IN ('true', 'yes', 'y', '1') THEN 'Approved' WHEN LOWER(TRIM(approved)) IN ('false', 'no', 'n', '0') THEN 'Not Approved' ELSE 'Unknown' END"
        synonyms: [approval state, reimbursement status, payment status]
        role: SliceKey
      - id: expense_date
        type: derived
        logic: "STR_TO_DATE(expense_date, '%Y-%m-%d')"
        synonyms: [spend date, transaction date, incurred date]
        role: TimeIndex
      - id: expense_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(expense_date, '%Y-%m-%d')))"
        synonyms: [fiscal year, year of spend]
        role: MeasureCandidate
      - id: expense_quarter
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(expense_date, '%Y-%m-%d'))) || '-Q' || QUARTER(STR_TO_DATE(expense_date, '%Y-%m-%d'))"
        synonyms: [spend quarter, quarterly period]
        role: SliceKey
      - id: expense_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(expense_date, '%Y-%m-%d'))"
        synonyms: [spend month, monthly period, reporting month]
        role: SliceKey
      - id: cost_band
        type: derived
        logic: "CASE WHEN cost < 50 THEN 'Under 50' WHEN cost < 200 THEN '50 to 199' WHEN cost < 500 THEN '200 to 499' ELSE '500 and Above' END"
        synonyms: [expense size, amount tier, spend bracket]
        role: SliceKey
      - id: expense_description
        type: physical
        column: "expense_description"
        column_in_sql: "expense_description"
        synonyms: [expense purpose, expense details, spend notes, memo]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - approved (longtext): Indicator of whether the expense has been approved for reimbursement or payment.
        values: 'true' (31) = Expense has been approved for reimbursement or payment.
      - cost (double): The monetary amount of the expense.
      - expense_date (longtext): The date on which the expense was incurred.
      - expense_description (longtext): Free-text narrative describing the purpose or details of the expense.
      - expense_id (longtext): The unique identifier for an individual expense record.
      - link_to_budget (longtext): Foreign key reference to the budget record that this expense is charged against.
      - link_to_member (longtext): Foreign key reference to the member record who incurred or submitted the expense.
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
    measures:
      - id: amount
        expr: "SUM(amount)"
        synonyms: [income amount, value, received sum]
        desc: "The monetary value of the income received."
      - id: total_income
        expr: "SUM(amount)"
        synonyms: [total revenue, gross income, total receipts, total funds raised]
        desc: "Sum of all income amounts received."
      - id: income_record_count
        expr: "COUNT(income_id)"
        synonyms: [number of income entries, transaction count, number of receipts]
        desc: "Number of income records."
      - id: average_income_amount
        expr: "AVG(amount)"
        synonyms: [average receipt, mean income, average payment amount]
        desc: "Average monetary value per income record."
      - id: largest_income_amount
        expr: "MAX(amount)"
        synonyms: [maximum income, largest receipt, peak income]
        desc: "Highest single income amount recorded."
      - id: smallest_income_amount
        expr: "MIN(amount)"
        synonyms: [minimum income, smallest receipt, lowest income]
        desc: "Lowest single income amount recorded."
      - id: distinct_contributing_members
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [unique members, number of contributing members, active payers]
        desc: "Count of unique member accounts linked to income records."
      - id: average_income_per_member
        expr: "CAST(SUM(amount) AS REAL) / NULLIF(COUNT(DISTINCT link_to_member), 0)"
        synonyms: [income per member, average member contribution, member yield]
        desc: "Total income divided by the number of distinct contributing members."
    dimensions:
      - id: source
        type: physical
        column: "source"
        column_in_sql: "source"
        synonyms: [income source, payer, origin]
        role: SliceKey
      - id: income_source
        type: derived
        logic: "source"
        synonyms: [income type, payer category, funding source, revenue source]
        role: SliceKey
      - id: income_date
        type: derived
        logic: "STR_TO_DATE(date_received, '%Y-%m-%d')"
        synonyms: [received date, receipt date, payment date]
        role: TimeIndex
      - id: income_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(date_received, '%Y-%m-%d')))"
        synonyms: [year received, fiscal year, annual period]
        role: MeasureCandidate
      - id: income_quarter
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(date_received, '%Y-%m-%d'))) || '-Q' || QUARTER(STR_TO_DATE(date_received, '%Y-%m-%d'))"
        synonyms: [quarter, fiscal quarter, quarterly period]
        role: SliceKey
      - id: income_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(date_received, '%Y-%m-%d'))"
        synonyms: [month, monthly period, receipt month]
        role: SliceKey
      - id: amount_band
        type: derived
        logic: "CASE WHEN amount < 50 THEN 'Small (under 50)' WHEN amount < 200 THEN 'Medium (50 to 199)' WHEN amount < 500 THEN 'Large (200 to 499)' ELSE 'Major (500 and over)' END"
        synonyms: [amount tier, income size category, contribution band]
        role: SliceKey
      - id: has_notes
        type: derived
        logic: "CASE WHEN notes IS NULL OR TRIM(notes) = '' THEN 'No' ELSE 'Yes' END"
        synonyms: [has comments, annotated flag, notes present]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - amount (bigint) [unit: USD]: The monetary value of the income received.
        values: '50' (33) = Standard dues amount, likely a per-member fee.; '200' (1); '3000' (1); '1000' (1)
      - date_received (longtext): The date on which the income was received.
      - income_id (longtext): The unique identifier for an income record.
      - link_to_member (longtext): Reference that links the income record to the associated member account.
      - notes (longtext): Free-text comments or additional details recorded about the income entry.
      - source (longtext): The origin or category of the income, such as the payer or income type.
        values: 'Dues' (33) = Membership fees paid by club members.; 'Fundraising' (1) = Money raised through club fundraising activities.; 'School Appropration' (1) = School-allocated funding; misspelled, meaning appropriation.; 'Sponsorship' (1) = Money contributed by an external sponsor.
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.income.link_to_member = student_club.member.member_id"
        cardinality: many_to_one
  - table_name: attendance
    name: "Student Club Event Attendance Records"
    type: Physical Table
    measures:
      - id: total_attendance_records
        expr: "COUNT(*)"
        synonyms: [total attendances, attendance count, total check-ins, participation records]
        desc: "Count of all member-event attendance records in the table."
      - id: distinct_attending_members
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [unique attendees, active members, members who attended, unique participants]
        desc: "Number of unique members who attended at least one event."
      - id: distinct_events_attended
        expr: "COUNT(DISTINCT link_to_event)"
        synonyms: [events with attendance, events held, active events, unique events]
        desc: "Number of unique events that had at least one recorded attendee."
      - id: avg_attendees_per_event
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT link_to_event), 0)"
        synonyms: [average event attendance, avg turnout per event, mean attendance per event]
        desc: "Average number of attendance records per event that had attendance."
      - id: avg_events_per_member
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT link_to_member), 0)"
        synonyms: [average participation per member, events per member, member engagement frequency, avg attendance per member]
        desc: "Average number of event attendances per member who attended at least one event."
    dimensions:
      - id: member_reference
        type: derived
        logic: "link_to_member"
        synonyms: [member id, member key, attendee id, member link]
        role: SliceKey
      - id: event_reference
        type: derived
        logic: "link_to_event"
        synonyms: [event id, event key, activity id, event link]
        role: SliceKey
      - id: member_event_pair_key
        type: derived
        logic: "link_to_member || '|' || link_to_event"
        synonyms: [attendance key, member event combination, attendance pair id, composite attendance key]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - link_to_event (longtext): A reference that connects the record to its associated event.
      - link_to_member (longtext): A reference that connects the record to its associated member profile.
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
      - id: total_budget_amount
        expr: "SUM(amount)"
        synonyms: [total allocation, total budget, allocated funds, budget total]
        desc: "Sum of all budget amounts allocated across budget records."
      - id: total_spent
        expr: "SUM(spent)"
        synonyms: [total expenditure, actual spend, amount spent, total disbursed]
        desc: "Sum of the budget amounts consumed to date."
      - id: total_remaining
        expr: "SUM(remaining)"
        synonyms: [remaining funds, unspent balance, available budget, remaining balance]
        desc: "Sum of the budget funds that have not yet been spent."
      - id: budget_utilization_rate
        expr: "CAST(SUM(spent) AS REAL) / NULLIF(SUM(amount), 0)"
        synonyms: [budget usage, percent of budget used, spend ratio, utilization percentage]
        desc: "Share of total budget amount that has been spent, calculated as total spent divided by total budget amount."
      - id: average_budget_amount
        expr: "AVG(amount)"
        synonyms: [mean budget, average allocation, avg budget amount]
        desc: "Average budget amount per budget record."
      - id: budget_record_count
        expr: "COUNT(DISTINCT budget_id)"
        synonyms: [number of budgets, budget count, budget items]
        desc: "Count of distinct budget records."
      - id: event_count
        expr: "COUNT(DISTINCT link_to_event)"
        synonyms: [number of events, events funded, event total]
        desc: "Count of distinct events linked to budget records."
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
      - id: spend_status
        type: derived
        logic: "CASE WHEN spent > amount THEN 'Over Budget' ELSE 'Within Budget' END"
        synonyms: [overspend flag, budget compliance, over budget status]
        role: SliceKey
      - id: remaining_balance_status
        type: derived
        logic: "CASE WHEN remaining <= 0 THEN 'Fully Spent' ELSE 'Funds Available' END"
        synonyms: [balance status, funds availability, remaining funds group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - amount (bigint) [unit: currency units]: The monetary value of the budget transaction or allocation, stored as an integer.
        values: '150' (14) = Budget allocation or spending of 150 currency units; '75' (7) = Budget allocation or spending of 75 currency units; '20' (7) = Budget allocation or spending of 20 currency units; '25' (7) = Budget allocation or spending of 25 currency units; '10' (7) = Budget allocation or spending of 10 currency units; '55' (7) = Budget allocation or spending of 55 currency units; '300' (1) = Budget allocation or spending of 300 currency units; '350' (1) = Budget allocation or spending of 350 currency units; '155' (1) = Budget allocation or spending of 155 currency units
      - budget_id (longtext): The unique identifier for a budget record.
      - category (longtext): The classification group used to organize budget items or events by type.
        values: 'Food' (22) = Expenses for food and refreshments at club events; 'Advertisement' (15) = Expenses for promoting events and club activities; 'Speaker Gifts' (7) = Tokens of appreciation given to guest speakers; 'Parking' (7) = Parking fees paid for club events; 'Club T-Shirts' (1) = Purchases of club apparel or merchandise
      - event_status (longtext): The current lifecycle state of the event, such as planned, active, or completed.
        values: 'Open' (23) = Event is active and still accepting participants or spending; 'Closed' (22) = Event has ended and its budget is settled; 'Planning' (7) = Event is in preparation and not yet started
      - link_to_event (longtext): A reference or identifier that links the record to its associated event.
      - remaining (double) [unit: currency units]: The portion of the budget that has not yet been spent.
      - spent (double) [unit: currency units]: The amount of the budget that has been consumed to date.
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
    measures:
      - id: major_count
        expr: "COUNT(*)"
        synonyms: [number of majors, total majors, major total]
        desc: "Total number of academic major records in the table."
      - id: distinct_major_id_count
        expr: "COUNT(DISTINCT major_id)"
        synonyms: [unique major codes, distinct major IDs]
        desc: "Number of unique major identifiers."
      - id: distinct_major_name_count
        expr: "COUNT(DISTINCT major_name)"
        synonyms: [unique majors, distinct fields of study]
        desc: "Number of unique major names."
      - id: distinct_department_count
        expr: "COUNT(DISTINCT department)"
        synonyms: [department count, unique departments]
        desc: "Number of unique academic departments that house majors."
      - id: distinct_college_count
        expr: "COUNT(DISTINCT college)"
        synonyms: [college count, unique colleges, school count]
        desc: "Number of unique colleges or schools that offer majors."
      - id: majors_per_department
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT department), 0)"
        synonyms: [average majors per department, department major density]
        desc: "Average number of majors per academic department."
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
      - id: major_id
        type: physical
        column: "major_id"
        column_in_sql: "major_id"
        synonyms: [major code, major key, program ID]
        role: SliceKey
      - id: college_department_path
        type: derived
        logic: "college || ' > ' || department"
        synonyms: [college department hierarchy, org path, college-department]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - college (longtext): The name of the academic college or school that offers a program or houses a department.
        values: 'College of Agriculture and Applied Sciences' (36) = Academic unit for agriculture and applied science majors.; 'College of Humanities and Social Sciences' (24) = Academic unit for humanities and social science majors.; 'College of Education & Human Services' (13) = Academic unit for education and human services majors.; 'College of Science' (12) = Academic unit for natural and physical science majors.; 'College of Natural Resources' (9) = Academic unit for environmental and natural resource majors.; 'School of Business' (7) = Academic unit for business and management majors.; 'College of Engineering' (6) = Academic unit for engineering majors.; 'College of the Arts' (6) = Academic unit for fine and performing arts majors.
      - department (longtext): The name of the academic department to which a major or course belongs within a college.
      - major_id (longtext): The unique code or identifier assigned to an academic major.
      - major_name (longtext): The descriptive name of the academic major or field of study a student pursues.
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.major.major_id = student_club.member.link_to_major"
        cardinality: many_to_one
  - table_name: member
    name: "Student Club Membership Roster"
    type: Physical Table
    measures:
      - id: total_members
        expr: "COUNT(member_id)"
        synonyms: [member count, total membership, roster size, number of members]
        desc: "Count of member records in the roster."
      - id: distinct_members
        expr: "COUNT(DISTINCT member_id)"
        synonyms: [unique members, unique member count]
        desc: "Count of unique member identifiers in the roster."
      - id: members_with_email
        expr: "COUNT(CASE WHEN NOT email IS NULL AND email <> '' THEN member_id END)"
        synonyms: [members reachable by email, email contacts]
        desc: "Count of members who have a non-empty email address on file."
      - id: members_with_phone
        expr: "COUNT(CASE WHEN NOT phone IS NULL AND phone <> '' THEN member_id END)"
        synonyms: [members reachable by phone, phone contacts]
        desc: "Count of members who have a non-empty phone number on file."
      - id: email_completeness_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN NOT email IS NULL AND email <> '' THEN member_id END) AS REAL) / NULLIF(COUNT(member_id), 0)"
        synonyms: [email coverage, contactable by email rate, email data quality]
        desc: "Percentage of members with a non-empty email address on file."
      - id: distinct_positions
        expr: "COUNT(DISTINCT position)"
        synonyms: [role count, number of positions, distinct roles]
        desc: "Count of unique job titles or organizational roles held by members."
      - id: distinct_zip_codes
        expr: "COUNT(DISTINCT zip)"
        synonyms: [unique zip codes, geographic reach, number of zip codes]
        desc: "Count of unique ZIP codes represented across the membership."
      - id: distinct_majors
        expr: "COUNT(DISTINCT link_to_major)"
        synonyms: [unique majors, program count, number of academic programs]
        desc: "Count of unique major or academic program references linked to members."
      - id: avg_members_per_major
        expr: "CAST(COUNT(member_id) AS REAL) / NULLIF(COUNT(DISTINCT link_to_major), 0)"
        synonyms: [members per program, average major size, program density]
        desc: "Average number of members per distinct major or academic program."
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
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [role, club role, job title, officer position]
        role: SliceKey
      - id: t_shirt_size_group
        type: derived
        logic: "CASE WHEN UPPER(TRIM(t_shirt_size)) IN ('XS', 'S') THEN 'Small' WHEN UPPER(TRIM(t_shirt_size)) = 'M' THEN 'Medium' WHEN UPPER(TRIM(t_shirt_size)) IN ('L', 'XL', 'XXL', '2XL', '3XL') THEN 'Large' ELSE 'Other' END"
        synonyms: [size band, apparel size bucket, size tier]
        role: SliceKey
      - id: zip_code
        type: derived
        logic: "LPAD(CAST(zip AS TEXT), 5, '0')"
        synonyms: [postal code, zip, postcode, area code]
        role: SliceKey
      - id: email_domain
        type: derived
        logic: "CASE WHEN email LIKE '%@%' THEN LOWER(SUBSTRING_INDEX(email, '@', -1)) ELSE NULL END"
        synonyms: [email provider, email host, email suffix]
        role: SliceKey
      - id: has_email
        type: derived
        logic: "CASE WHEN NOT email IS NULL AND email <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [email on file, email available, contactable by email]
        role: SliceKey
      - id: has_phone
        type: derived
        logic: "CASE WHEN NOT phone IS NULL AND phone <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [phone on file, phone available, contactable by phone]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - email (longtext): The member's email address used for electronic communication and account contact.
      - first_name (longtext): The given name of the member.
      - last_name (longtext): The family name or surname of the member.
      - link_to_major (longtext): A reference or URL linking the record to its associated major or academic program.
      - member_id (longtext): The unique identifier assigned to each member in the system.
      - phone (longtext): The member's telephone number used for direct contact.
      - position (longtext): The job title or organizational role held by the member.
        values: 'Member' (26) = Regular club member with no leadership role; 'Inactive' (3) = Member currently not participating in club activities; 'President' (1) = Club president, top leadership role; 'Vice President' (1) = Second-in-command leader supporting the president; 'Treasurer' (1) = Officer responsible for club finances; 'Secretary' (1) = Officer responsible for club records and communications
      - t_shirt_size (longtext): The member's preferred apparel size category, such as S, M, L, or XL.
        values: 'Large' (13) = Member prefers large-sized apparel; 'Medium' (10) = Member prefers medium-sized apparel; 'X-Large' (8) = Member prefers extra-large-sized apparel; 'Small' (2) = Member prefers small-sized apparel
      - zip (bigint): The postal ZIP code of the member's address, stored as a numeric value that may drop leading zeros.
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
    measures:
      - id: total_events
        expr: "COUNT(event_id)"
        synonyms: [event count, number of events, event volume, total activities]
        desc: "Count of all event records in the catalog."
      - id: distinct_event_names
        expr: "COUNT(DISTINCT event_name)"
        synonyms: [unique event names, event name variety, distinct event labels]
        desc: "Count of unique event name labels used across events."
      - id: distinct_event_types
        expr: "COUNT(DISTINCT type)"
        synonyms: [event category count, number of event types, unique types]
        desc: "Count of unique event type categories represented in the catalog."
      - id: distinct_locations
        expr: "COUNT(DISTINCT location)"
        synonyms: [unique venues, location count, number of venues]
        desc: "Count of unique locations where events were held or recorded."
      - id: active_event_days
        expr: "COUNT(DISTINCT STR_TO_DATE(event_date, '%Y-%m-%d'))"
        synonyms: [event days, days with events, distinct event dates]
        desc: "Count of distinct calendar dates on which at least one event occurred. Assumes event_date values are in YYYY-MM-DD format."
      - id: events_with_notes
        expr: "COUNT(CASE WHEN TRIM(notes) <> '' THEN event_id END)"
        synonyms: [annotated events, events with comments, noted events]
        desc: "Count of events that have non-blank free-text notes or remarks."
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
      - id: event_id
        type: physical
        column: "event_id"
        column_in_sql: "event_id"
        synonyms: [event key, event identifier, event code]
        role: SliceKey
      - id: event_type
        type: derived
        logic: "type"
        synonyms: [event category, event classification, activity type]
        role: SliceKey
      - id: event_status
        type: derived
        logic: "status"
        synonyms: [event stage, lifecycle status, workflow state]
        role: SliceKey
      - id: event_location
        type: derived
        logic: "location"
        synonyms: [venue, place, event site]
        role: SliceKey
      - id: event_date_value
        type: derived
        logic: "STR_TO_DATE(event_date, '%Y-%m-%d')"
        synonyms: [date of event, event day, occurrence date]
        role: TimeIndex
      - id: event_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(event_date, '%Y-%m-%d')))"
        synonyms: [year, event calendar year, annual]
        role: MeasureCandidate
      - id: event_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(event_date, '%Y-%m-%d'))"
        synonyms: [monthly period, year-month, event period]
        role: SliceKey
      - id: has_notes
        type: derived
        logic: "CASE WHEN TRIM(notes) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [has comments, annotated flag, notes indicator]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - event_date (longtext): The date on which the event occurred, stored as text and requiring conversion to a date type for time-based analysis.
      - event_id (longtext): The unique identifier assigned to each individual event record.
      - event_name (longtext): The descriptive label that identifies the type of action or occurrence being tracked.
      - location (longtext): The geographic or physical place where the event occurred or was recorded.
        values: 'MU 215' (19) = Campus room 215, likely in the Memorial Union; 'Campus Soccer/Lacrosse stadium' (3) = On-campus soccer and lacrosse sports venue; '900 E. Washington St.' (2) = Off-campus street address venue; 'Campus Football stadium' (2) = On-campus football sports venue; 'Conference Room BA 452' (2) = Campus conference room BA 452; '100 W. Main Street' (2) = Off-campus street address venue; 'Campus Common' (1) = Open outdoor campus gathering space; '258 S. Maple St.' (1) = Off-campus street address venue; 'Various locations' (1) = Multiple unspecified sites used for the event; '45 N. Smith St.' (1) = Off-campus street address venue; '1308 106th Ave.' (1) = Off-campus street address venue; 'Campus Baseball Stadium' (1) = On-campus baseball sports venue
      - notes (longtext): Free-text comments or additional remarks entered about the event.
      - status (longtext): The current lifecycle or processing state of the event record.
        values: 'Closed' (18) = Event has concluded and is no longer active; 'Open' (13) = Event is active and accepting participation or activity; 'Planning' (11) = Event is being organized and has not yet occurred
      - type (longtext): The category or classification that the event belongs to.
        values: 'Meeting' (16) = Regular club business or member gathering; 'Guest Speaker' (7) = Talk or presentation by an invited speaker; 'Game' (6) = Sporting competition or match; 'Social' (4) = Informal event for club members to socialize; 'Community Service' (4) = Volunteer activity benefiting the local community; 'Election' (2) = Event for voting on club officers; 'Budget' (2) = Session to review or approve club finances; 'Registration' (1) = Session for member or event sign-up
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
    measures:
      - id: zip_code_count
        expr: "COUNT(*)"
        synonyms: [number of zip codes, zip records, total zip entries]
        desc: "Total number of ZIP code reference records in the lookup table."
      - id: distinct_zip_code_count
        expr: "COUNT(DISTINCT zip_code)"
        synonyms: [unique zip codes, distinct zips, zip code coverage]
        desc: "Number of unique ZIP codes in the lookup table."
      - id: distinct_city_count
        expr: "COUNT(DISTINCT city)"
        synonyms: [unique cities, city coverage, number of cities]
        desc: "Number of unique cities represented in the ZIP code lookup."
      - id: distinct_county_count
        expr: "COUNT(DISTINCT county)"
        synonyms: [unique counties, county coverage, number of counties]
        desc: "Number of unique counties or administrative subdivisions represented in the ZIP code lookup."
      - id: distinct_state_count
        expr: "COUNT(DISTINCT state)"
        synonyms: [unique states, state coverage, number of states]
        desc: "Number of unique states represented in the ZIP code lookup."
      - id: zip_codes_per_city
        expr: "CAST(COUNT(DISTINCT zip_code) AS REAL) / NULLIF(COUNT(DISTINCT city), 0)"
        synonyms: [zips per city, postal density, average zips per city]
        desc: "Average number of distinct ZIP codes per city, indicating how densely each city is subdivided into postal codes."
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
      - id: zip_code_padded
        type: derived
        logic: "LPAD(CAST(zip_code AS TEXT), 5, '0')"
        synonyms: [formatted zip, 5 digit zip, padded zip code]
        role: SliceKey
      - id: zip_prefix_3
        type: derived
        logic: "LEFT(LPAD(CAST(zip_code AS TEXT), 5, '0'), 3)"
        synonyms: [zip3, sectional center, zip prefix, 3 digit zip]
        role: SliceKey
      - id: census_region
        type: derived
        logic: "CASE WHEN short_state IN ('CT', 'ME', 'MA', 'NH', 'RI', 'VT', 'NJ', 'NY', 'PA') THEN 'Northeast' WHEN short_state IN ('IL', 'IN', 'MI', 'OH', 'WI', 'IA', 'KS', 'MN', 'MO', 'NE', 'ND', 'SD') THEN 'Midwest' WHEN short_state IN ('DE', 'DC', 'FL', 'GA', 'MD', 'NC', 'SC', 'VA', 'WV', 'AL', 'KY', 'MS', 'TN', 'AR', 'LA', 'OK', 'TX') THEN 'South' WHEN short_state IN ('AZ', 'CO', 'ID', 'MT', 'NV', 'NM', 'UT', 'WY', 'AK', 'CA', 'HI', 'OR', 'WA') THEN 'West' ELSE 'Other' END"
        synonyms: [region, us region, geographic region, census division]
        role: SliceKey
      - id: city_state
        type: derived
        logic: "city || ', ' || short_state"
        synonyms: [city and state, location, metro label]
        role: SliceKey
      - id: location_type
        type: derived
        logic: "type"
        synonyms: [type, record type, location category, classification]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - city (longtext): The name of the city or municipality where the location is situated.
      - county (longtext): The county or administrative subdivision within a state where the location is situated.
      - short_state (longtext): The abbreviated two-letter code for the state or province where the location is situated.
      - state (longtext): The full name of the state or province where the location is situated.
      - type (longtext): The category or classification that describes the kind of record or location this entry represents.
        values: 'Standard' (29,973) = Regular ZIP code covering residential or business street delivery addresses; 'PO Box' (9,438) = ZIP code used only for post office box delivery; 'Unique' (2,466) = ZIP code assigned to a single organization or specific high-volume recipient
      - zip_code (bigint): The postal code assigned to the area where the location is situated, used for mail delivery and geographic grouping.
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.zip_code.zip_code = student_club.member.zip"
        cardinality: many_to_one
