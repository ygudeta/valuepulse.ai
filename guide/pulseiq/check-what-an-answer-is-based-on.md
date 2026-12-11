---
title: "Check what an answer is based on"
description: "See how PulseIQ computed an answer, how much of the data it covers, its assumptions and the reasoning behind it."
---

Every data product answer tells you what it rests on: the measure, how much of the data appears, the assumptions it made, which tables it read and the steps it took. Use this to decide whether you can trust and reuse the answer.

## Before you start

- This applies to answers from a data product. Enterprise and web answers show their sources instead.

## Steps

1. Ask a question about a data product.
2. Read the **Based on** line under the answer card. It shows:
   - how the metric is computed, for example *Sum of booking revenue*;
   - the coverage, for example "9 of 45 airports appear" or "All 45 airports appear", or "Cut at 200 rows" when the result was cut;
   - why some items are missing, for example "only airports with departing flights that have bookings".
3. If the line ends with **Assumptions (n)**, select it to list the assumptions PulseIQ made. Select **Show less** to fold them.
4. Select the **Ontology** tab on the answer card. It shows:
   - "Asked against *product*" and the business terms **Matched in your question**;
   - the ontology, with entities marked **Used**, **Connected** or **Not used**;
   - **Data products**: "*u* of *n* used to answer", with the tables that weren't read greyed out.
5. To see the steps, expand **Reasoning** above the answer.

![Based on line with its assumptions expanded under an answer](../images/pulseiq/check-what-an-answer-is-based-on-1.webp)

## What happens next

- If the coverage is partial or an assumption is wrong, ask again with more detail, for example name the period or the measure.
- If the answer is wrong, tell the data team. See [Rate an answer](rate-an-answer.md).
- If the data product has no ontology yet, the **Ontology** tab says "No ontology for this product yet, so the answer was mapped to its tables directly."

## Related

- [Read an answer's tabs](read-an-answer.md)
- [Ontology](../ontology/index.md)
