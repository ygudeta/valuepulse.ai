semantic_models:
  - table_name: expense
    name: "Student Club Expense Records"
    type: Physical Table
    measures:
      - id: cost
        expr: "SUM(cost)"
        synonyms: [expense amount, amount spent, expense value]
        desc: "The monetary amount of the expense incurred."
      - id: total_cost
        expr: "SUM(cost)"
        synonyms: [total spend, total expenditure, total expenses]
        desc: "Sum of all expense amounts recorded in the table."
      - id: expense_count
        expr: "COUNT(DISTINCT expense_id)"
        synonyms: [number of expenses, transaction count, expense records]
        desc: "Number of distinct expense records."
      - id: average_expense_cost
        expr: "AVG(cost)"
        synonyms: [mean expense, average spend per expense, avg expense amount]
        desc: "Average monetary amount per expense record."
      - id: max_expense_cost
        expr: "MAX(cost)"
        synonyms: [largest expense, highest single spend]
        desc: "Largest single expense amount recorded."
      - id: min_expense_cost
        expr: "MIN(cost)"
        synonyms: [smallest expense, lowest single spend]
        desc: "Smallest single expense amount recorded."
      - id: approved_expense_total
        expr: "SUM(CASE WHEN LOWER(approved) IN ('yes', 'true', '1', 'approved') THEN cost ELSE 0 END)"
        synonyms: [authorized spend, approved spend, reimbursable total]
        desc: "Sum of expense amounts whose approved status indicates autho..."
      - id: unapproved_expense_total
        expr: "SUM(CASE WHEN LOWER(approved) IN ('yes', 'true', '1', 'approved') THEN 0 ELSE cost END)"
        synonyms: [pending spend, unauthorized spend, outstanding expenses]
        desc: "Sum of expense amounts whose approved status does not indica..."
      - id: approval_rate
        expr: "CAST(COUNT(CASE WHEN LOWER(approved) IN ('yes', 'true', '1', 'approved') THEN expense_id END) AS REAL) / NULLIF(COUNT(expense_id), 0)"
        synonyms: [approval percentage, percent approved, approval ratio]
        desc: "Share of expense records that are approved, expressed as a p..."
      - id: distinct_budget_count
        expr: "COUNT(DISTINCT link_to_budget)"
        synonyms: [budgets used, active budget count]
        desc: "Number of distinct budget references that expenses are linke..."
      - id: distinct_member_count
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [spenders, members with expenses, unique submitters]
        desc: "Number of distinct members who incurred or submitted expense..."
    dimensions:
      - id: approved
        type: physical
        column: "approved"
        column_in_sql: "approved"
        synonyms: [approval status, is approved, authorization status]
        role: SliceKey
      - id: expense_day
        type: derived
        logic: "DATE(expense_date)"
        synonyms: [expense date, transaction date, spend date]
        role: TimeIndex
      - id: expense_month
        type: derived
        logic: "DATE_TRUNC('MONTH', DATE(expense_date))"
        synonyms: [spend month, monthly period, month of expense]
        role: TimeIndex
      - id: expense_year
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(expense_date))"
        synonyms: [fiscal year, year of spend]
        role: MeasureCandidate
      - id: approval_status
        type: derived
        logic: "CASE WHEN LOWER(approved) IN ('yes', 'true', '1', 'approved') THEN 'Approved' WHEN LOWER(approved) IN ('no', 'false', '0', 'rejected') THEN 'Not Approved' ELSE 'Unknown' END"
        synonyms: [authorization status, payment status, approval group]
        role: SliceKey
      - id: approved_raw
        type: derived
        logic: "approved"
        synonyms: [raw approval status, approval code]
        role: SliceKey
      - id: cost_band
        type: derived
        logic: "CASE WHEN cost < 50 THEN 'Small (under 50)' WHEN cost < 200 THEN 'Medium (50 to 199.99)' ELSE 'Large (200 and above)' END"
        synonyms: [expense size, spend tier, amount range]
        role: SliceKey
      - id: budget_reference
        type: derived
        logic: "link_to_budget"
        synonyms: [budget id, budget link, budget code]
        role: SliceKey
      - id: member_reference
        type: derived
        logic: "link_to_member"
        synonyms: [member id, submitter id, spender id]
        role: SliceKey
      - id: expense_description
        type: physical
        column: "expense_description"
        column_in_sql: "expense_description"
        synonyms: [purpose, expense note, spend description]
        role: SliceKey
      - id: expense_id
        type: physical
        column: "expense_id"
        column_in_sql: "expense_id"
        synonyms: [expense reference, transaction id, record id]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - approved (longtext)
      - cost (double)
      - expense_date (longtext)
      - expense_description (longtext)
      - expense_id (longtext)
      - link_to_budget (longtext)
      - link_to_member (longtext)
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
        synonyms: [income amount, value, payment amount]
        desc: "The monetary value of the income received, stored as a whole..."
      - id: total_income
        expr: "SUM(amount)"
        synonyms: [total revenue, gross income, total funds received, income total]
        desc: "Sum of all income amounts received across the selected recor..."
      - id: average_income_per_entry
        expr: "AVG(amount)"
        synonyms: [average income, mean income, average payment amount, avg income per record]
        desc: "Average monetary value of an individual income record."
      - id: income_entry_count
        expr: "COUNT(income_id)"
        synonyms: [number of income transactions, income record count, payment count, number of donations]
        desc: "Number of income records recorded."
      - id: distinct_contributing_members
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [unique contributing members, active contributors, members who paid, unique members with income]
        desc: "Count of unique members linked to at least one income record..."
      - id: distinct_income_sources
        expr: "COUNT(DISTINCT source)"
        synonyms: [number of sources, unique payers, funding source count]
        desc: "Count of unique income sources or payers."
      - id: max_income_entry
        expr: "MAX(amount)"
        synonyms: [maximum income, largest donation, top single payment]
        desc: "Highest single income amount received."
      - id: min_income_entry
        expr: "MIN(amount)"
        synonyms: [minimum income, smallest donation, lowest single payment]
        desc: "Lowest single income amount received."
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
        synonyms: [source, payer, funding source, income origin, income type]
        role: SliceKey
      - id: income_date
        type: derived
        logic: "STR_TO_DATE(date_received, '%Y-%m-%d')"
        synonyms: [received date, payment date, date of income, transaction date]
        role: TimeIndex
      - id: income_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(date_received, '%Y-%m-%d')))"
        synonyms: [fiscal year, year received, annual period]
        role: MeasureCandidate
      - id: income_quarter
        type: derived
        logic: "'Q' || QUARTER(STR_TO_DATE(date_received, '%Y-%m-%d'))"
        synonyms: [quarter, fiscal quarter, received quarter]
        role: SliceKey
      - id: income_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(date_received, '%Y-%m-%d'))"
        synonyms: [month, monthly period, year-month, reporting month]
        role: SliceKey
      - id: income_amount_band
        type: derived
        logic: "CASE WHEN amount < 50 THEN 'Under 50' WHEN amount BETWEEN 50 AND 199 THEN '50 to 199' WHEN amount BETWEEN 200 AND 499 THEN '200 to 499' ELSE '500 and Above' END"
        synonyms: [amount range, income size band, contribution tier, donation bracket]
        role: SliceKey
      - id: member_reference
        type: derived
        logic: "link_to_member"
        synonyms: [member id, member link, contributor id, payer member]
        role: SliceKey
      - id: has_notes
        type: derived
        logic: "CASE WHEN TRIM(notes) = '' THEN 'No' ELSE 'Yes' END"
        synonyms: [has comments, annotated income, note flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - amount (bigint)
      - date_received (longtext)
      - income_id (longtext)
      - link_to_member (longtext)
      - notes (longtext)
      - source (longtext)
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
        synonyms: [total attendances, attendance count, total check-ins]
        desc: "Count of member-event attendance rows, representing total re..."
      - id: unique_members_attended
        expr: "COUNT(DISTINCT link_to_member)"
        synonyms: [active members, distinct attending members, members who attended]
        desc: "Count of distinct members who attended at least one event."
      - id: unique_events_attended
        expr: "COUNT(DISTINCT link_to_event)"
        synonyms: [events with attendance, distinct events, events held]
        desc: "Count of distinct events that have at least one recorded att..."
      - id: avg_attendees_per_event
        expr: "CAST(COUNT(*) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT link_to_event), 0)"
        synonyms: [average event attendance, avg turnout per event, mean attendance per event]
        desc: "Average number of attendance records per event that has atte..."
      - id: avg_events_attended_per_member
        expr: "CAST(COUNT(*) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT link_to_member), 0)"
        synonyms: [average participation per member, avg events per member, member engagement rate]
        desc: "Average number of attendance records per member who attended..."
    dimensions:
      - id: member_id
        type: derived
        logic: "link_to_member"
        synonyms: [member reference, member key, attendee ID]
        role: SliceKey
      - id: event_id
        type: derived
        logic: "link_to_event"
        synonyms: [event reference, event key, event ID]
        role: SliceKey
      - id: member_event_attendance_key
        type: derived
        logic: "link_to_member || '|' || link_to_event"
        synonyms: [attendance pair key, composite attendance ID, member-event key]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - link_to_event (longtext)
      - link_to_member (longtext)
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
        synonyms: [budget amount, allocated amount, budget value]
        desc: "The total monetary amount allocated in the budget, in whole ..."
      - id: remaining
        expr: "SUM(remaining)"
        synonyms: [remaining balance, available budget, unspent amount]
        desc: "The portion of the budget amount that has not yet been spent..."
      - id: spent
        expr: "SUM(spent)"
        synonyms: [expenditure, actual spend, amount used]
        desc: "The portion of the budget amount that has been expended to d..."
      - id: total_budget_amount
        expr: "SUM(amount)"
        synonyms: [total allocated budget, total budget, budget allocation sum]
        desc: "Sum of all allocated budget amounts across budget records."
      - id: total_spent
        expr: "SUM(spent)"
        synonyms: [total expenditure, actual spend, total expenses]
        desc: "Sum of the amounts expended to date across all budget record..."
      - id: total_remaining
        expr: "SUM(remaining)"
        synonyms: [remaining funds, unspent budget, available budget balance]
        desc: "Sum of the unspent budget balances across all budget records..."
      - id: budget_utilization_rate
        expr: "CAST(SUM(spent) AS REAL) / NULLIF(SUM(amount), 0)"
        synonyms: [budget utilization, percent of budget used, spend rate]
        desc: "Proportion of total allocated budget that has been spent, ca..."
      - id: remaining_budget_rate
        expr: "CAST(SUM(remaining) AS REAL) / NULLIF(SUM(amount), 0)"
        synonyms: [percent remaining, unspent budget rate, budget headroom rate]
        desc: "Proportion of total allocated budget that remains unspent, c..."
      - id: budget_record_count
        expr: "COUNT(budget_id)"
        synonyms: [number of budget lines, budget line count, record count]
        desc: "Count of budget records (line items)."
      - id: average_budget_amount
        expr: "AVG(amount)"
        synonyms: [mean budget, average allocation, avg budget per line]
        desc: "Average allocated budget amount per budget record."
      - id: average_spent_per_record
        expr: "AVG(spent)"
        synonyms: [mean spend per line, average expenditure, avg spend]
        desc: "Average amount spent per budget record."
    dimensions:
      - id: event_status
        type: physical
        column: "event_status"
        column_in_sql: "event_status"
        synonyms: [event state, status, lifecycle stage]
        role: SliceKey
      - id: category
        type: physical
        column: "category"
        column_in_sql: "category"
        synonyms: [budget category, expense type, classification]
        role: SliceKey
      - id: budget_utilization_band
        type: derived
        logic: "CASE WHEN amount IS NULL OR amount = 0 THEN 'No Budget' WHEN CAST(spent AS REAL) / CAST(amount AS REAL) < 0.5 THEN 'Under 50%' WHEN CAST(spent AS REAL) / CAST(amount AS REAL) <= 1 THEN '50-100%' ELSE 'Over Budget' END"
        synonyms: [spend band, utilization group, utilization category, spend level]
        role: SliceKey
      - id: budget_overspend_flag
        type: derived
        logic: "CASE WHEN spent > amount THEN 'Over Budget' ELSE 'Within Budget' END"
        synonyms: [overspend status, over budget indicator, budget breach flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - amount (bigint)
      - budget_id (longtext)
      - category (longtext)
      - event_status (longtext)
      - link_to_event (longtext)
      - remaining (double)
      - spent (double)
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
        synonyms: [number of majors, total majors, major records]
        desc: "Total number of academic major records in the table."
      - id: distinct_major_count
        expr: "COUNT(DISTINCT major_id)"
        synonyms: [unique majors, distinct majors, unique major codes]
        desc: "Number of unique academic majors, counted by major_id."
      - id: distinct_major_name_count
        expr: "COUNT(DISTINCT major_name)"
        synonyms: [unique major names, distinct field of study names]
        desc: "Number of unique major names in the table."
      - id: distinct_department_count
        expr: "COUNT(DISTINCT department)"
        synonyms: [department count, unique departments]
        desc: "Number of unique academic departments that administer majors..."
      - id: distinct_college_count
        expr: "COUNT(DISTINCT college)"
        synonyms: [college count, unique colleges, unique schools]
        desc: "Number of unique colleges or schools that contain majors."
      - id: avg_majors_per_department
        expr: "CAST(COUNT(DISTINCT major_id) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT department), 0)"
        synonyms: [majors per department, average department program size]
        desc: "Average number of distinct majors per distinct department."
    dimensions:
      - id: college
        type: physical
        column: "college"
        column_in_sql: "college"
        synonyms: [school, academic division, faculty]
        role: SliceKey
      - id: department
        type: physical
        column: "department"
        column_in_sql: "department"
        synonyms: [academic unit, division, program area]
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
        synonyms: [major code, major key, program code]
        role: SliceKey
      - id: college_department_path
        type: derived
        logic: "college || ' > ' || department"
        synonyms: [college department hierarchy, org path, college-department]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - college (longtext)
      - department (longtext)
      - major_id (longtext)
      - major_name (longtext)
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.major.major_id = student_club.member.link_to_major"
        cardinality: many_to_one
  - table_name: member
    name: "Student Club Membership Roster"
    type: Physical Table
    measures:
      - id: total_members
        expr: "COUNT(DISTINCT member_id)"
        synonyms: [member count, headcount, total headcount, number of members]
        desc: "Count of distinct members in the roster."
      - id: distinct_positions
        expr: "COUNT(DISTINCT position)"
        synonyms: [number of roles, distinct roles, position count]
        desc: "Count of distinct positions, titles, or offices held by memb..."
      - id: distinct_majors
        expr: "COUNT(DISTINCT link_to_major)"
        synonyms: [number of majors, major count, distinct academic programs]
        desc: "Count of distinct major links represented among members."
      - id: distinct_zip_codes
        expr: "COUNT(DISTINCT zip)"
        synonyms: [number of zip codes, distinct postal codes, geographic spread]
        desc: "Count of distinct ZIP or postal codes where members are loca..."
      - id: distinct_t_shirt_sizes
        expr: "COUNT(DISTINCT t_shirt_size)"
        synonyms: [size variety, number of shirt sizes]
        desc: "Count of distinct t-shirt sizes requested by members."
    dimensions:
      - id: zip
        type: physical
        column: "zip"
        column_in_sql: "zip"
        synonyms: [postal code, ZIP code, zip code]
        role: MeasureCandidate
      - id: member_id
        type: physical
        column: "member_id"
        column_in_sql: "member_id"
        synonyms: [member key, member number, student member ID]
        role: SliceKey
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [role, title, office, member position]
        role: SliceKey
      - id: member_role_group
        type: derived
        logic: "CASE WHEN LOWER(position) IN ('president', 'vice president', 'treasurer', 'secretary') THEN 'Officer' ELSE 'General Member' END"
        synonyms: [officer vs member, leadership group, role category]
        role: SliceKey
      - id: t_shirt_size
        type: physical
        column: "t_shirt_size"
        column_in_sql: "t_shirt_size"
        synonyms: [shirt size, clothing size, merch size]
        role: SliceKey
      - id: zip_code
        type: derived
        logic: "zip"
        synonyms: [postal code, zip, postcode, area code]
        role: MeasureCandidate
      - id: major_link
        type: derived
        logic: "link_to_major"
        synonyms: [major, academic program, field of study, major reference]
        role: SliceKey
      - id: email_domain
        type: derived
        logic: "SUBSTRING_INDEX(email, '@', -1)"
        synonyms: [email provider, email host, institution domain]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - email (longtext)
      - first_name (longtext)
      - last_name (longtext)
      - link_to_major (longtext)
      - member_id (longtext)
      - phone (longtext)
      - position (longtext)
      - t_shirt_size (longtext)
      - zip (bigint)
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
        synonyms: [event count, number of events, events held]
        desc: "Count of all event records in the register."
      - id: distinct_event_types
        expr: "COUNT(DISTINCT type)"
        synonyms: [event type count, number of event categories, programming variety]
        desc: "Count of unique event categories offered by the club."
      - id: distinct_locations
        expr: "COUNT(DISTINCT location)"
        synonyms: [venue count, number of venues, unique locations]
        desc: "Count of unique places where events were held or scheduled."
      - id: distinct_event_dates
        expr: "COUNT(DISTINCT event_date)"
        synonyms: [active event days, unique event days, event days]
        desc: "Count of unique dates on which at least one event occurred o..."
      - id: cancelled_events
        expr: "COUNT(CASE WHEN LOWER(TRIM(status)) = 'cancelled' THEN event_id END)"
        synonyms: [cancellations, cancelled count, events cancelled]
        desc: "Count of events whose status is cancelled."
      - id: event_cancellation_rate
        expr: "CAST(COUNT(CASE WHEN LOWER(TRIM(status)) = 'cancelled' THEN event_id END) AS REAL) / NULLIF(COUNT(event_id), 0)"
        synonyms: [cancellation rate, cancel percentage, event cancel ratio]
        desc: "Share of all events that were cancelled, expressed as a prop..."
      - id: events_with_notes
        expr: "COUNT(CASE WHEN NOT notes IS NULL AND TRIM(notes) <> '' THEN event_id END)"
        synonyms: [events annotated, documented events, events with remarks]
        desc: "Count of events that have non-blank free-text notes recorded..."
      - id: avg_events_per_active_month
        expr: "CAST(COUNT(event_id) AS REAL) / NULLIF(COUNT(DISTINCT STRFTIME('%Y-%m', STR_TO_DATE(event_date, '%Y-%m-%d'))), 0)"
        synonyms: [monthly event average, events per month, average monthly activity]
        desc: "Average number of events per calendar month in which at leas..."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, current stage, event status]
        role: SliceKey
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [event type, category, classification]
        role: SliceKey
      - id: event_status
        type: derived
        logic: "status"
        synonyms: [status, lifecycle state, event state, workflow stage]
        role: SliceKey
      - id: event_type
        type: derived
        logic: "type"
        synonyms: [category, event category, event classification, kind of event]
        role: SliceKey
      - id: event_name
        type: physical
        column: "event_name"
        column_in_sql: "event_name"
        synonyms: [event title, event label, event description]
        role: SliceKey
      - id: event_location
        type: derived
        logic: "location"
        synonyms: [venue, place, event venue, location name]
        role: SliceKey
      - id: event_date_value
        type: derived
        logic: "STR_TO_DATE(event_date, '%Y-%m-%d')"
        synonyms: [date, scheduled date, occurrence date, day of event]
        role: TimeIndex
      - id: event_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(event_date, '%Y-%m-%d')))"
        synonyms: [year, event calendar year, annual]
        role: MeasureCandidate
      - id: event_quarter
        type: derived
        logic: "'Q' || QUARTER(STR_TO_DATE(event_date, '%Y-%m-%d'))"
        synonyms: [quarter, fiscal quarter, event quarter]
        role: SliceKey
      - id: event_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(event_date, '%Y-%m-%d'))"
        synonyms: [month, year month, monthly period, event period]
        role: SliceKey
      - id: event_day_of_week
        type: derived
        logic: "DAYNAME(STR_TO_DATE(event_date, '%Y-%m-%d'))"
        synonyms: [weekday, day name, day of week]
        role: SliceKey
      - id: is_cancelled
        type: derived
        logic: "CASE WHEN LOWER(TRIM(status)) = 'cancelled' THEN 'Cancelled' ELSE 'Not Cancelled' END"
        synonyms: [cancellation flag, cancelled indicator, cancel status]
        role: SliceKey
      - id: has_notes
        type: derived
        logic: "CASE WHEN NOT notes IS NULL AND TRIM(notes) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [documented, has remarks, annotated flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - event_date (longtext)
      - event_id (longtext)
      - event_name (longtext)
      - location (longtext)
      - notes (longtext)
      - status (longtext)
      - type (longtext)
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
      - id: zip_code_record_count
        expr: "COUNT(*)"
        synonyms: [number of zip codes, zip code count, ZIP records]
        desc: "Total number of ZIP code reference records."
      - id: distinct_zip_code_count
        expr: "COUNT(DISTINCT zip_code)"
        synonyms: [unique zip codes, distinct ZIPs, ZIP coverage]
        desc: "Number of unique ZIP codes in the directory."
      - id: distinct_city_count
        expr: "COUNT(DISTINCT city)"
        synonyms: [unique cities, city coverage, number of cities]
        desc: "Number of unique cities covered by the ZIP code directory."
      - id: distinct_county_count
        expr: "COUNT(DISTINCT county)"
        synonyms: [unique counties, county coverage, number of counties]
        desc: "Number of unique counties covered by the ZIP code directory."
      - id: distinct_state_count
        expr: "COUNT(DISTINCT state)"
        synonyms: [unique states, state coverage, number of states]
        desc: "Number of unique states or regions covered by the ZIP code d..."
      - id: distinct_city_state_count
        expr: "COUNT(DISTINCT city || ', ' || short_state)"
        synonyms: [unique city-state pairs, distinct cities by state, city-state coverage]
        desc: "Number of unique city and state code combinations, used to a..."
    dimensions:
      - id: short_state
        type: physical
        column: "short_state"
        column_in_sql: "short_state"
        synonyms: [state code, state abbreviation, state postal code]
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
        synonyms: [county name, administrative district, parish]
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
      - id: state_name
        type: derived
        logic: "state"
        synonyms: [state, state full name, region name]
        role: SliceKey
      - id: state_code
        type: derived
        logic: "short_state"
        synonyms: [state abbreviation, state code, short state]
        role: SliceKey
      - id: county_name
        type: derived
        logic: "county"
        synonyms: [county, administrative subdivision, parish or borough]
        role: SliceKey
      - id: city_name
        type: derived
        logic: "city"
        synonyms: [city, municipality, town]
        role: SliceKey
      - id: city_state
        type: derived
        logic: "city || ', ' || short_state"
        synonyms: [city and state, location label, city state label]
        role: SliceKey
      - id: location_type
        type: derived
        logic: "type"
        synonyms: [record type, entity type, ZIP type, classification]
        role: SliceKey
      - id: zip_code_value
        type: derived
        logic: "zip_code"
        synonyms: [zip, postal code, zip code number]
        role: MeasureCandidate
      - id: zip_code_padded
        type: derived
        logic: "LPAD(CAST(zip_code AS TEXT), 5, '0')"
        synonyms: [5-digit zip, formatted zip, padded postal code]
        role: SliceKey
      - id: zip_prefix_3digit
        type: derived
        logic: "CAST(FLOOR(CAST(zip_code AS REAL) / 100) AS INTEGER)"
        synonyms: [ZIP3, sectional center, SCF prefix, 3-digit zip]
        role: MeasureCandidate
      - id: postal_zone
        type: derived
        logic: "CASE WHEN zip_code < 10000 THEN 'Zone 0 - Northeast' WHEN zip_code < 20000 THEN 'Zone 1 - New York and Pennsylvania' WHEN zip_code < 30000 THEN 'Zone 2 - Mid-Atlantic and Southeast' WHEN zip_code < 40000 THEN 'Zone 3 - Southeast and South' WHEN zip_code < 50000 THEN 'Zone 4 - Great Lakes and Ohio Valley' WHEN zip_code < 60000 THEN 'Zone 5 - Upper Midwest' WHEN zip_code < 70000 THEN 'Zone 6 - Central Midwest' WHEN zip_code < 80000 THEN 'Zone 7 - South Central' WHEN zip_code < 90000 THEN 'Zone 8 - Mountain West' ELSE 'Zone 9 - West and Pacific' END"
        synonyms: [national zone, USPS zone, ZIP region, geographic zone]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - city (longtext)
      - county (longtext)
      - short_state (longtext)
      - state (longtext)
      - type (longtext)
      - zip_code (bigint)
    joins:
      - target_table: member
        condition: "LEFT JOIN student_club.member ON student_club.zip_code.zip_code = student_club.member.zip"
        cardinality: many_to_one
