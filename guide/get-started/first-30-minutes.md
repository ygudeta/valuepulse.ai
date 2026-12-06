---
title: "Your first 30 minutes"
description: "A guided tour: sign in, find a data product, ask PulseIQ about it, and turn the answer into a report you can share."
---

In this tutorial you follow Maya Chen, an operations analyst at Acme Air. She signs in for the first time, finds the
airline data product, asks PulseIQ about delays, and saves a short report to WorkIQ. Use your own company's data
product wherever the steps say *Airline 360*.

## Before you start

- You need a valuepulse account for your company. Your administrator invites you or lets your email domain sign in.
- Your role needs access to **PulseIQ**, **Products** and **WorkIQ**. The default *Everyone* team can find data
  products and read their documentation. To see the **data** inside a product you may need to request access
  (step 4 shows how).
- Have an authenticator app on your phone in case your company requires two-step verification.

## 1. Sign in (2 minutes)

1. Open your company's valuepulse address in a browser.
2. On the **Login or Sign up** page, choose **Continue with Microsoft** or **Continue with Google**.
3. Sign in with your work account.
4. If you see **Set up two-step verification**, scan the QR code with your authenticator app, enter the 6-digit code
   and select **Verify**. Save the recovery codes it shows (**Copy codes** or **Download .txt**), then select
   **I've saved them, continue**.

You land on **PulseIQ**, the home page.

![Login or Sign up page with Continue with Microsoft and Continue with Google](../images/get-started/first-30-minutes-1.webp)

## 2. Look around (3 minutes)

1. Look at the top bar. It shows the modules your role can open: **PulseIQ**, **WorkIQ**, **CollabIQ**, **PulseBI**,
   **Products**, **Explorer** and **DecisionIQ**. Hover over each name to read what it does.
2. Hover over the moon or sun icon and pick **Light**, **Dark** or **System**.
3. Hover over your avatar to see **Profile**, **Sign-in security** and **Logout**.

## 3. Find a data product (5 minutes)

1. Press **Ctrl K** (or **⌘ K** on a Mac) to open search.
2. Type `airline`. Results are grouped by kind, for example **Products**, **Queries** and **Chats**.
3. Use the arrow keys to move and **Enter** to open *Airline 360*. You can also select **Products** in the top bar and
   open the product card.
4. Read the product. Its tabs include **Details**, **Glossary**, **Insights**, **Semantics**, **Permissions** and
   **Audit**. The card's options also open **Lineage** and **Ontology**.
5. Check the status. **Certified** means a named reviewer has checked the product. **Draft** means it is still being
   worked on.

![Acme Air Operations 360 product open on the Details tab, with its ontology, Status and Assets](../images/get-started/first-30-minutes-2.webp)

## 4. Get access to the data, if you need it (2 minutes)

If you can read the description but not the data, PulseIQ and the **Insights** tab tell you so.

1. Open the product's options and choose **Request data access**.
2. Under **Why do you need it?**, say why you need the access (at least a sentence). Under **For how long?**, choose 7, 14, 30, 60 or 90 days.
   Internal products allow up to 90 days by default, Confidential products up to 30 days and Restricted products up
   to 14 days.
3. Select **Send request**. The product owner gets an email and decides. You get an email when it's decided.

You can follow or withdraw your request in **Settings › Access Management › Access requests**, on the
**My requests** tab.

## 5. Ask PulseIQ a question (8 minutes)

1. Select **PulseIQ** in the top bar. Make sure **Chat** is selected above the box.
2. In **Ask PulseIQ anything**, type `@` and start typing `Airline`. Pick *Airline 360* from the list with the arrow
   keys and **Enter**. This pins your question to that product.
3. Finish the question, for example: `Which 5 routes had the most delayed flights last month? Show a bar chart.`
4. Press **Enter** or select **Send prompt**.
5. Read the answer. Open the answer's details to see the chart, the table, the SQL it ran and where the data came from.
   See [Read an answer's tabs](../pulseiq/read-an-answer.md).
6. Ask a follow-up in the same chat, for example `Now only for flights out of SFO.`

> **Note:** To have PulseIQ plan several queries and write a cited report, turn on **Deep research**. It takes a few
> minutes.

![PulseIQ answer about delayed Acme Air flights, traced through the ontology, with bars by origin and destination airport](../images/get-started/first-30-minutes-3.webp)

## 6. Keep the answer (5 minutes)

Choose one or both:

- **Save to WorkIQ** under the answer saves it as a PowerPoint or PDF in WorkIQ.
- **Add to dashboard** adds the chart to a PulseBI board.

## 7. Make a one-page report in Work mode (5 minutes)

1. Select **New chat** in the left menu, then select **Work** above the box.
2. Pick a format: **Auto**, **Slides**, **Document**, **Excel** or **PDF**.
3. Describe the report, for example: `A one-page delay summary for the COO, Airline 360 data only, no web research.`
4. Wait while PulseIQ researches and writes the file. A preview opens next to the chat.
5. Ask for changes in the box, for example `Add a table of the 10 worst airports.`
6. Select **Save to WorkIQ**.
7. Select **WorkIQ** in the top bar. Your file is there. Open it to edit, share or download it.

![Work mode with a document preview next to the chat and the Save to WorkIQ button](../images/get-started/first-30-minutes-4.webp)

## What happens next

- Share the file with Daniel Okafor and Liam Patel: see [WorkIQ](../workiq/index.md).
- Build a live dashboard on the same product: see [PulseBI](../pulsebi/index.md).
- Learn the ideas behind products, certification and access: see [Key concepts](key-concepts.md).
