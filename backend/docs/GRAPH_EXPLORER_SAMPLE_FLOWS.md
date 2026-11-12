# Graph Explorer API — Complete Sample Flows (TPC-H)

> Step-by-step walkthrough of every route with realistic request/response payloads.
> Product: TPC-H dataset (7 tables: CUSTOMER, ORDERS, LINEITEM, SUPPLIER, PART, NATION, REGION).

---

## User Journey Overview

```
Step 1  GET    /products/1/ontology/graph                          → Page loads concept graph
Step 2  POST   /products/1/ontology/graph/traverse                 → User clicks "Supplier" concept → load supplier rows
Step 3  POST   /products/1/ontology/graph/traverse                 → User clicks "Supplier#86" data node → load its orders
Step 4  GET    /products/1/ontology/graph/concept/customer_abc123   → User opens Customer concept detail
Step 5  POST   /products/1/ontology/graph/query                    → User types NL query → graph redraws + table
```

Each step below includes the full request and response JSON.

---

## Step 1: Page Load

```
GET /products/1/ontology/graph
```

### Response

```json
{
  "domain": "TPC-H Industry Benchmark",
  "description": "A standard database benchmark simulating a wholesale supplier's operations including customers, orders, parts, and suppliers across global regions.",
  "concepts": [
    {
      "key": "OntologyConcept/customer_abc123",
      "iri": "https://valuepulse.ai/ont/1/class/Customer",
      "name": "Customer",
      "description": "A person or organization that places orders for parts from suppliers.",
      "type": "Person",
      "symbol": "account-tie",
      "color": "#3B82F6",
      "mappedTables": ["Table/CUSTOMER"],
      "datatypeProperties": [
        { "name": "name", "dataType": "xsd:string", "description": "Customer full name" },
        { "name": "segment", "dataType": "xsd:string", "description": "Market segment (BUILDING, AUTOMOBILE, MACHINERY, HOUSEHOLD)" },
        { "name": "nation", "dataType": "xsd:string", "description": "Customer's country of residence" }
      ],
      "subClassOf": [],
      "attributeCount": 3,
      "instanceCount": 150000
    },
    {
      "key": "OntologyConcept/order_def456",
      "iri": "https://valuepulse.ai/ont/1/class/Order",
      "name": "Order",
      "description": "A sales order placed by a customer containing one or more line items.",
      "type": "Event",
      "symbol": "receipt-text",
      "color": "#10B981",
      "mappedTables": ["Table/ORDERS"],
      "datatypeProperties": [
        { "name": "orderDate", "dataType": "xsd:date", "description": "Date the order was placed" },
        { "name": "totalPrice", "dataType": "xsd:decimal", "description": "Total order amount" },
        { "name": "status", "dataType": "xsd:string", "description": "Order status (O=open, F=final, P=pending)" }
      ],
      "subClassOf": [],
      "attributeCount": 3,
      "instanceCount": 1500000
    },
    {
      "key": "OntologyConcept/orderline_ghi789",
      "iri": "https://valuepulse.ai/ont/1/class/OrderLine",
      "name": "OrderLine",
      "description": "An individual line item within an order, referencing a specific part supplied by a supplier.",
      "type": "Event",
      "symbol": "format-list-bulleted",
      "color": "#10B981",
      "mappedTables": ["Table/LINEITEM"],
      "datatypeProperties": [
        { "name": "quantity", "dataType": "xsd:integer", "description": "Number of units ordered" },
        { "name": "extendedPrice", "dataType": "xsd:decimal", "description": "Line item total before discount" },
        { "name": "discount", "dataType": "xsd:decimal", "description": "Discount percentage applied (0.0-0.1)" }
      ],
      "subClassOf": ["https://valuepulse.ai/ont/1/class/Order"],
      "attributeCount": 3,
      "instanceCount": 6001215
    },
    {
      "key": "OntologyConcept/supplier_jkl012",
      "iri": "https://valuepulse.ai/ont/1/class/Supplier",
      "name": "Supplier",
      "description": "A vendor that supplies parts to the wholesale business.",
      "type": "Organization",
      "symbol": "truck-delivery",
      "color": "#F59E0B",
      "mappedTables": ["Table/SUPPLIER"],
      "datatypeProperties": [
        { "name": "name", "dataType": "xsd:string", "description": "Supplier company name" },
        { "name": "accountBalance", "dataType": "xsd:decimal", "description": "Supplier account balance" },
        { "name": "nation", "dataType": "xsd:string", "description": "Supplier's country of operation" }
      ],
      "subClassOf": [],
      "attributeCount": 3,
      "instanceCount": 10000
    },
    {
      "key": "OntologyConcept/part_mno345",
      "iri": "https://valuepulse.ai/ont/1/class/Product",
      "name": "Product",
      "description": "A part or product available for purchase from suppliers.",
      "type": "Asset",
      "symbol": "package-variant",
      "color": "#8B5CF6",
      "mappedTables": ["Table/PART"],
      "datatypeProperties": [
        { "name": "name", "dataType": "xsd:string", "description": "Part descriptive name" },
        { "name": "brand", "dataType": "xsd:string", "description": "Brand identifier" },
        { "name": "retailPrice", "dataType": "xsd:decimal", "description": "Suggested retail price" }
      ],
      "subClassOf": [],
      "attributeCount": 3,
      "instanceCount": 200000
    },
    {
      "key": "OntologyConcept/nation_pqr678",
      "iri": "https://valuepulse.ai/ont/1/class/Country",
      "name": "Country",
      "description": "A nation where customers or suppliers are located.",
      "type": "Location",
      "symbol": "earth",
      "color": "#EF4444",
      "mappedTables": ["Table/NATION"],
      "datatypeProperties": [
        { "name": "name", "dataType": "xsd:string", "description": "Country name" },
        { "name": "region", "dataType": "xsd:string", "description": "Region this country belongs to" }
      ],
      "subClassOf": [],
      "attributeCount": 2,
      "instanceCount": 25
    },
    {
      "key": "OntologyConcept/region_stu901",
      "iri": "https://valuepulse.ai/ont/1/class/Region",
      "name": "Region",
      "description": "A geographic region grouping multiple countries (e.g., ASIA, EUROPE, AMERICA).",
      "type": "Location",
      "symbol": "earth",
      "color": "#EF4444",
      "mappedTables": ["Table/REGION"],
      "datatypeProperties": [
        { "name": "name", "dataType": "xsd:string", "description": "Region name (ASIA, EUROPE, AMERICA, AFRICA, MIDDLE EAST)" }
      ],
      "subClassOf": [],
      "attributeCount": 1,
      "instanceCount": 5
    }
  ],
  "edges": [
    {
      "source": "OntologyConcept/customer_abc123",
      "target": "OntologyConcept/order_def456",
      "sourceName": "Customer",
      "targetName": "Order",
      "label": "PLACES",
      "inverse": "IS_PLACED_BY",
      "description": "A customer places one or more sales orders.",
      "cardinality": "1:N"
    },
    {
      "source": "OntologyConcept/order_def456",
      "target": "OntologyConcept/orderline_ghi789",
      "sourceName": "Order",
      "targetName": "OrderLine",
      "label": "CONTAINS",
      "inverse": "PART_OF",
      "description": "An order contains one or more line items.",
      "cardinality": "1:N"
    },
    {
      "source": "OntologyConcept/orderline_ghi789",
      "target": "OntologyConcept/supplier_jkl012",
      "sourceName": "OrderLine",
      "targetName": "Supplier",
      "label": "SUPPLIED_BY",
      "inverse": "SUPPLIES",
      "description": "A line item is fulfilled by a specific supplier.",
      "cardinality": "N:1"
    },
    {
      "source": "OntologyConcept/orderline_ghi789",
      "target": "OntologyConcept/part_mno345",
      "sourceName": "OrderLine",
      "targetName": "Product",
      "label": "REFERENCES",
      "inverse": "REFERENCED_BY",
      "description": "A line item references a specific part/product.",
      "cardinality": "N:1"
    },
    {
      "source": "OntologyConcept/customer_abc123",
      "target": "OntologyConcept/nation_pqr678",
      "sourceName": "Customer",
      "targetName": "Country",
      "label": "LOCATED_IN",
      "inverse": "HOME_OF",
      "description": "A customer is located in a country.",
      "cardinality": "N:1"
    },
    {
      "source": "OntologyConcept/supplier_jkl012",
      "target": "OntologyConcept/nation_pqr678",
      "sourceName": "Supplier",
      "targetName": "Country",
      "label": "LOCATED_IN",
      "inverse": "HOME_OF",
      "description": "A supplier is located in a country.",
      "cardinality": "N:1"
    },
    {
      "source": "OntologyConcept/nation_pqr678",
      "target": "OntologyConcept/region_stu901",
      "sourceName": "Country",
      "targetName": "Region",
      "label": "PART_OF",
      "inverse": "CONTAINS",
      "description": "A country is part of a geographic region.",
      "cardinality": "N:1"
    }
  ]
}
```

**UI state after Step 1:**
- Concept graph rendered with 7 nodes (Customer, Order, OrderLine, Supplier, Product, Country, Region)
- 7 edges connecting them with verb labels (PLACES, CONTAINS, SUPPLIED_BY, etc.)
- Nodes colored by type: Person=blue, Event=green, Organization=amber, Asset=purple, Location=red
- Each node shows instance count badge (e.g., "150K" on Customer, "6M" on OrderLine)
- User can hover for description tooltip

---

## Step 2: User Clicks "Supplier" Concept Node

The user clicks the Supplier concept node to see actual supplier data.

```
POST /products/1/ontology/graph/traverse
```

### Request

```json
{
  "conceptId": "OntologyConcept/supplier_jkl012",
  "instanceKey": null,
  "limit": 10
}
```

### Response

```json
{
  "nodes": [
    {
      "id": "SUPPLIER:1",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000001",
      "primaryKey": { "column": "s_suppkey", "value": 1 },
      "attributes": {
        "name": "Supplier#000000001",
        "accountBalance": 7311.32,
        "nation": "ARGENTINA"
      }
    },
    {
      "id": "SUPPLIER:2",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000002",
      "primaryKey": { "column": "s_suppkey", "value": 2 },
      "attributes": {
        "name": "Supplier#000000002",
        "accountBalance": 3846.39,
        "nation": "BRAZIL"
      }
    },
    {
      "id": "SUPPLIER:3",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000003",
      "primaryKey": { "column": "s_suppkey", "value": 3 },
      "attributes": {
        "name": "Supplier#000000003",
        "accountBalance": 8039.01,
        "nation": "CANADA"
      }
    },
    {
      "id": "SUPPLIER:4",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000004",
      "primaryKey": { "column": "s_suppkey", "value": 4 },
      "attributes": {
        "name": "Supplier#000000004",
        "accountBalance": 3937.55,
        "nation": "EGYPT"
      }
    },
    {
      "id": "SUPPLIER:5",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000005",
      "primaryKey": { "column": "s_suppkey", "value": 5 },
      "attributes": {
        "name": "Supplier#000000005",
        "accountBalance": 1797.25,
        "nation": "ETHIOPIA"
      }
    },
    {
      "id": "SUPPLIER:6",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000006",
      "primaryKey": { "column": "s_suppkey", "value": 6 },
      "attributes": {
        "name": "Supplier#000000006",
        "accountBalance": 9350.69,
        "nation": "FRANCE"
      }
    },
    {
      "id": "SUPPLIER:7",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000007",
      "primaryKey": { "column": "s_suppkey", "value": 7 },
      "attributes": {
        "name": "Supplier#000000007",
        "accountBalance": 7515.70,
        "nation": "GERMANY"
      }
    },
    {
      "id": "SUPPLIER:8",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000008",
      "primaryKey": { "column": "s_suppkey", "value": 8 },
      "attributes": {
        "name": "Supplier#000000008",
        "accountBalance": 4641.48,
        "nation": "INDIA"
      }
    },
    {
      "id": "SUPPLIER:9",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000009",
      "primaryKey": { "column": "s_suppkey", "value": 9 },
      "attributes": {
        "name": "Supplier#000000009",
        "accountBalance": 9407.52,
        "nation": "INDONESIA"
      }
    },
    {
      "id": "SUPPLIER:10",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000010",
      "primaryKey": { "column": "s_suppkey", "value": 10 },
      "attributes": {
        "name": "Supplier#000000010",
        "accountBalance": 6407.72,
        "nation": "IRAN"
      }
    }
  ],
  "edges": [],
  "pagination": {
    "total": 10000,
    "returned": 10,
    "hasMore": true,
    "limit": 10
  },
  "sourceConceptId": "OntologyConcept/supplier_jkl012"
}
```

**UI state after Step 2:**
- 10 Supplier data nodes appear around/under the Supplier concept node
- Each data node shows: label (Supplier#000000001), nation attribute, balance
- Nodes are amber-colored (inherited from concept type color)
- "Load more (9,990 remaining)" button visible (hasMore=true)
- No edges yet — these are standalone instances
- User can scroll through the supplier list

---

## Step 3: User Clicks "Supplier#000000001" Data Node

The user clicks a specific supplier to see its connected orders/line items.

```
POST /products/1/ontology/graph/traverse
```

### Request

```json
{
  "conceptId": "OntologyConcept/supplier_jkl012",
  "instanceKey": "1",
  "limit": 10
}
```

### Response

The backend finds the ontology path: Supplier ←SUPPLIED_BY← OrderLine. It looks up the FK (l_suppkey → s_suppkey), then queries LINEITEM WHERE l_suppkey = 1.

```json
{
  "nodes": [
    {
      "id": "LINEITEM:110737",
      "conceptKey": "OntologyConcept/orderline_ghi789",
      "conceptType": "OrderLine",
      "label": "LineItem#1-110737",
      "primaryKey": { "column": "l_orderkey", "value": 110737 },
      "attributes": {
        "quantity": 30,
        "extendedPrice": 35173.40,
        "discount": 0.03
      }
    },
    {
      "id": "LINEITEM:211013",
      "conceptKey": "OntologyConcept/orderline_ghi789",
      "conceptType": "OrderLine",
      "label": "LineItem#1-211013",
      "primaryKey": { "column": "l_orderkey", "value": 211013 },
      "attributes": {
        "quantity": 43,
        "extendedPrice": 63321.85,
        "discount": 0.08
      }
    },
    {
      "id": "LINEITEM:54216",
      "conceptKey": "OntologyConcept/orderline_ghi789",
      "conceptType": "OrderLine",
      "label": "LineItem#1-54216",
      "primaryKey": { "column": "l_orderkey", "value": 54216 },
      "attributes": {
        "quantity": 8,
        "extendedPrice": 10189.76,
        "discount": 0.10
      }
    },
    {
      "id": "LINEITEM:86529",
      "conceptKey": "OntologyConcept/orderline_ghi789",
      "conceptType": "OrderLine",
      "label": "LineItem#1-86529",
      "primaryKey": { "column": "l_orderkey", "value": 86529 },
      "attributes": {
        "quantity": 17,
        "extendedPrice": 22695.63,
        "discount": 0.01
      }
    },
    {
      "id": "LINEITEM:137407",
      "conceptKey": "OntologyConcept/orderline_ghi789",
      "conceptType": "OrderLine",
      "label": "LineItem#1-137407",
      "primaryKey": { "column": "l_orderkey", "value": 137407 },
      "attributes": {
        "quantity": 36,
        "extendedPrice": 46366.56,
        "discount": 0.06
      }
    },
    {
      "id": "LINEITEM:149864",
      "conceptKey": "OntologyConcept/orderline_ghi789",
      "conceptType": "OrderLine",
      "label": "LineItem#1-149864",
      "primaryKey": { "column": "l_orderkey", "value": 149864 },
      "attributes": {
        "quantity": 12,
        "extendedPrice": 16124.28,
        "discount": 0.04
      }
    },
    {
      "id": "LINEITEM:173788",
      "conceptKey": "OntologyConcept/orderline_ghi789",
      "conceptType": "OrderLine",
      "label": "LineItem#1-173788",
      "primaryKey": { "column": "l_orderkey", "value": 173788 },
      "attributes": {
        "quantity": 22,
        "extendedPrice": 28362.10,
        "discount": 0.00
      }
    },
    {
      "id": "LINEITEM:52312",
      "conceptKey": "OntologyConcept/orderline_ghi789",
      "conceptType": "OrderLine",
      "label": "LineItem#1-52312",
      "primaryKey": { "column": "l_orderkey", "value": 52312 },
      "attributes": {
        "quantity": 44,
        "extendedPrice": 55734.24,
        "discount": 0.05
      }
    },
    {
      "id": "LINEITEM:80904",
      "conceptKey": "OntologyConcept/orderline_ghi789",
      "conceptType": "OrderLine",
      "label": "LineItem#1-80904",
      "primaryKey": { "column": "l_orderkey", "value": 80904 },
      "attributes": {
        "quantity": 19,
        "extendedPrice": 24156.79,
        "discount": 0.02
      }
    },
    {
      "id": "LINEITEM:196749",
      "conceptKey": "OntologyConcept/orderline_ghi789",
      "conceptType": "OrderLine",
      "label": "LineItem#1-196749",
      "primaryKey": { "column": "l_orderkey", "value": 196749 },
      "attributes": {
        "quantity": 5,
        "extendedPrice": 7865.35,
        "discount": 0.09
      }
    }
  ],
  "edges": [
    {
      "source": "LINEITEM:110737",
      "target": "SUPPLIER:1",
      "verb": "SUPPLIED_BY",
      "fkColumn": "l_suppkey",
      "fkValue": 1
    },
    {
      "source": "LINEITEM:211013",
      "target": "SUPPLIER:1",
      "verb": "SUPPLIED_BY",
      "fkColumn": "l_suppkey",
      "fkValue": 1
    },
    {
      "source": "LINEITEM:54216",
      "target": "SUPPLIER:1",
      "verb": "SUPPLIED_BY",
      "fkColumn": "l_suppkey",
      "fkValue": 1
    },
    {
      "source": "LINEITEM:86529",
      "target": "SUPPLIER:1",
      "verb": "SUPPLIED_BY",
      "fkColumn": "l_suppkey",
      "fkValue": 1
    },
    {
      "source": "LINEITEM:137407",
      "target": "SUPPLIER:1",
      "verb": "SUPPLIED_BY",
      "fkColumn": "l_suppkey",
      "fkValue": 1
    },
    {
      "source": "LINEITEM:149864",
      "target": "SUPPLIER:1",
      "verb": "SUPPLIED_BY",
      "fkColumn": "l_suppkey",
      "fkValue": 1
    },
    {
      "source": "LINEITEM:173788",
      "target": "SUPPLIER:1",
      "verb": "SUPPLIED_BY",
      "fkColumn": "l_suppkey",
      "fkValue": 1
    },
    {
      "source": "LINEITEM:52312",
      "target": "SUPPLIER:1",
      "verb": "SUPPLIED_BY",
      "fkColumn": "l_suppkey",
      "fkValue": 1
    },
    {
      "source": "LINEITEM:80904",
      "target": "SUPPLIER:1",
      "verb": "SUPPLIED_BY",
      "fkColumn": "l_suppkey",
      "fkValue": 1
    },
    {
      "source": "LINEITEM:196749",
      "target": "SUPPLIER:1",
      "verb": "SUPPLIED_BY",
      "fkColumn": "l_suppkey",
      "fkValue": 1
    }
  ],
  "pagination": {
    "total": 627,
    "returned": 10,
    "hasMore": true,
    "limit": 10
  },
  "sourceConceptId": "OntologyConcept/supplier_jkl012"
}
```

**UI state after Step 3:**
- 10 OrderLine data nodes (green) fan out from Supplier#1
- Each edge labeled "SUPPLIED_BY" pointing from line item to supplier
- Each OrderLine node shows quantity, price, discount
- Graph has grown: Supplier concept → 10 supplier instances → 1 clicked → 10 line items
- User can click any OrderLine node to see its Product (via REFERENCES edge)
- "Load more (617 remaining)" for additional line items

---

## Step 4: User Opens Customer Concept Detail Panel

User right-clicks (or long-presses) the Customer concept node to see its full detail.

```
GET /products/1/ontology/graph/concept/customer_abc123
```

### Response

```json
{
  "key": "OntologyConcept/customer_abc123",
  "iri": "https://valuepulse.ai/ont/1/class/Customer",
  "name": "Customer",
  "description": "A person or organization that places orders for parts from suppliers. Each customer belongs to a market segment and is located in a specific country.",
  "type": "Person",
  "color": "#3B82F6",
  "symbol": "account-tie",
  "subClassOf": [],
  "mappedTables": [
    {
      "tableId": "Table/CUSTOMER",
      "tableName": "CUSTOMER",
      "schema": "industry",
      "database": "tpch",
      "columnCount": 8,
      "estimatedRows": 150000
    }
  ],
  "datatypeProperties": [
    {
      "name": "name",
      "iri": "https://valuepulse.ai/ont/1/attr/Customer.name",
      "dataType": "xsd:string",
      "description": "Customer full name"
    },
    {
      "name": "segment",
      "iri": "https://valuepulse.ai/ont/1/attr/Customer.segment",
      "dataType": "xsd:string",
      "description": "Market segment (BUILDING, AUTOMOBILE, MACHINERY, HOUSEHOLD)"
    },
    {
      "name": "nation",
      "iri": "https://valuepulse.ai/ont/1/attr/Customer.nation",
      "dataType": "xsd:string",
      "description": "Customer's country of residence"
    },
    {
      "name": "phone",
      "iri": "https://valuepulse.ai/ont/1/attr/Customer.phone",
      "dataType": "xsd:string",
      "description": "Customer phone number"
    },
    {
      "name": "accountBalance",
      "iri": "https://valuepulse.ai/ont/1/attr/Customer.accountBalance",
      "dataType": "xsd:decimal",
      "description": "Customer account balance"
    }
  ],
  "outgoingRelationships": [
    {
      "verb": "PLACES",
      "targetConcept": "Order",
      "targetConceptId": "OntologyConcept/order_def456",
      "cardinality": "1:N",
      "description": "A customer places one or more sales orders."
    },
    {
      "verb": "LOCATED_IN",
      "targetConcept": "Country",
      "targetConceptId": "OntologyConcept/nation_pqr678",
      "cardinality": "N:1",
      "description": "A customer is located in a country."
    }
  ],
  "incomingRelationships": [],
  "constraints": [
    {
      "property": "name",
      "type": "minCount",
      "value": "1",
      "severity": "Violation"
    },
    {
      "property": "phone",
      "type": "pattern",
      "value": "^[0-9]{2}-[0-9]{3}-[0-9]{3}-[0-9]{4}$",
      "severity": "Violation"
    },
    {
      "property": "accountBalance",
      "type": "minInclusive",
      "value": "-999.99",
      "severity": "Warning"
    },
    {
      "property": "accountBalance",
      "type": "maxInclusive",
      "value": "9999.99",
      "severity": "Warning"
    }
  ],
  "sampleData": [
    {
      "c_custkey": 1,
      "c_name": "Customer#000000001",
      "c_address": "IVhzIApeRb ot,c,E",
      "c_nationkey": 15,
      "c_phone": "25-989-741-2988",
      "c_acctbal": 711.56,
      "c_mktsegment": "BUILDING",
      "c_comment": "to the carefully regular instructions integrate quickly across the dependencies. f"
    },
    {
      "c_custkey": 2,
      "c_name": "Customer#000000002",
      "c_address": "XSTf4,NCwDVaWNe6tEgvwfmRchLXak",
      "c_nationkey": 13,
      "c_phone": "23-768-687-3665",
      "c_acctbal": 121.82,
      "c_mktsegment": "AUTOMOBILE",
      "c_comment": "l accounts. blithely ironic theodolites integrate boldly: caref"
    },
    {
      "c_custkey": 3,
      "c_name": "Customer#000000003",
      "c_address": "MG9kdTD2WBHm",
      "c_nationkey": 1,
      "c_phone": "11-719-748-3364",
      "c_acctbal": 7498.63,
      "c_mktsegment": "AUTOMOBILE",
      "c_comment": " deposits eat slyly ironic, even instructions. express foxes detect slyly. blithely even accounts abov"
    },
    {
      "c_custkey": 4,
      "c_name": "Customer#000000004",
      "c_address": "XxVSJsLAGtnH4tOQhVOujZ5",
      "c_nationkey": 4,
      "c_phone": "14-128-190-5943",
      "c_acctbal": 2894.49,
      "c_mktsegment": "MACHINERY",
      "c_comment": "al, regular dependencies serve carefully blithely final requests. carefully regular accounts sleep "
    },
    {
      "c_custkey": 5,
      "c_name": "Customer#000000005",
      "c_address": "KvpyuHCplrB84WgAiGV6gL9zg0X",
      "c_nationkey": 3,
      "c_phone": "13-750-942-6364",
      "c_acctbal": 7937.37,
      "c_mktsegment": "HOUSEHOLD",
      "c_comment": "ing to the carefully pending instructions. asymptotes sleep slyly blithely along the regular deposits. d"
    }
  ]
}
```

**UI state after Step 4:**
- Side panel opens with sections:
  - **Header:** "Customer" badge (blue), Person type, description paragraph
  - **Properties table:** name (string), segment (string), nation (string), phone (string), accountBalance (decimal) — each with description
  - **Outgoing Relationships:** PLACES → Order (1:N), LOCATED_IN → Country (N:1) — each clickable
  - **Mapped Tables:** CUSTOMER table in industry.tpch, 8 columns, 150K rows
  - **Constraints:** 4 rules — name must exist, phone must match regex pattern, balance must be between -999.99 and 9999.99
  - **Sample Data:** 5-row preview showing actual customer records with all 8 columns

---

## Step 5: User Types Natural Language Query

The user types "Which suppliers have the highest revenue in the APAC region?" into the query bar. The graph redraws with actual data instances AND a table appears beside it.

```
POST /products/1/ontology/graph/query
```

### Request

```json
{
  "query": "Which suppliers have the highest revenue in the APAC region?"
}
```

### Response

```json
{
  "nodes": [
    {
      "id": "REGION:2",
      "conceptKey": "OntologyConcept/region_stu901",
      "conceptType": "Region",
      "label": "ASIA",
      "primaryKey": { "column": "r_regionkey", "value": 2 },
      "attributes": {
        "name": "ASIA"
      }
    },
    {
      "id": "NATION:4",
      "conceptKey": "OntologyConcept/nation_pqr678",
      "conceptType": "Country",
      "label": "CHINA",
      "primaryKey": { "column": "n_nationkey", "value": 4 },
      "attributes": {
        "name": "CHINA",
        "region": "ASIA"
      }
    },
    {
      "id": "NATION:9",
      "conceptKey": "OntologyConcept/nation_pqr678",
      "conceptType": "Country",
      "label": "INDONESIA",
      "primaryKey": { "column": "n_nationkey", "value": 9 },
      "attributes": {
        "name": "INDONESIA",
        "region": "ASIA"
      }
    },
    {
      "id": "NATION:18",
      "conceptKey": "OntologyConcept/nation_pqr678",
      "conceptType": "Country",
      "label": "JAPAN",
      "primaryKey": { "column": "n_nationkey", "value": 18 },
      "attributes": {
        "name": "JAPAN",
        "region": "ASIA"
      }
    },
    {
      "id": "NATION:8",
      "conceptKey": "OntologyConcept/nation_pqr678",
      "conceptType": "Country",
      "label": "INDIA",
      "primaryKey": { "column": "n_nationkey", "value": 8 },
      "attributes": {
        "name": "INDIA",
        "region": "ASIA"
      }
    },
    {
      "id": "SUPPLIER:86",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000086",
      "primaryKey": { "column": "s_suppkey", "value": 86 },
      "attributes": {
        "name": "Supplier#000000086",
        "accountBalance": 9129.27,
        "nation": "CHINA"
      }
    },
    {
      "id": "SUPPLIER:14",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000014",
      "primaryKey": { "column": "s_suppkey", "value": 14 },
      "attributes": {
        "name": "Supplier#000000014",
        "accountBalance": 7638.57,
        "nation": "JAPAN"
      }
    },
    {
      "id": "SUPPLIER:57",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000057",
      "primaryKey": { "column": "s_suppkey", "value": 57 },
      "attributes": {
        "name": "Supplier#000000057",
        "accountBalance": 5651.90,
        "nation": "INDONESIA"
      }
    },
    {
      "id": "SUPPLIER:33",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000033",
      "primaryKey": { "column": "s_suppkey", "value": 33 },
      "attributes": {
        "name": "Supplier#000000033",
        "accountBalance": 4328.11,
        "nation": "INDIA"
      }
    },
    {
      "id": "SUPPLIER:71",
      "conceptKey": "OntologyConcept/supplier_jkl012",
      "conceptType": "Supplier",
      "label": "Supplier#000000071",
      "primaryKey": { "column": "s_suppkey", "value": 71 },
      "attributes": {
        "name": "Supplier#000000071",
        "accountBalance": 8734.44,
        "nation": "CHINA"
      }
    }
  ],
  "edges": [
    {
      "source": "REGION:2",
      "target": "NATION:4",
      "verb": "CONTAINS",
      "fkColumn": "n_regionkey",
      "fkValue": 2
    },
    {
      "source": "REGION:2",
      "target": "NATION:9",
      "verb": "CONTAINS",
      "fkColumn": "n_regionkey",
      "fkValue": 2
    },
    {
      "source": "REGION:2",
      "target": "NATION:18",
      "verb": "CONTAINS",
      "fkColumn": "n_regionkey",
      "fkValue": 2
    },
    {
      "source": "REGION:2",
      "target": "NATION:8",
      "verb": "CONTAINS",
      "fkColumn": "n_regionkey",
      "fkValue": 2
    },
    {
      "source": "NATION:4",
      "target": "SUPPLIER:86",
      "verb": "HOME_OF",
      "fkColumn": "s_nationkey",
      "fkValue": 4
    },
    {
      "source": "NATION:4",
      "target": "SUPPLIER:71",
      "verb": "HOME_OF",
      "fkColumn": "s_nationkey",
      "fkValue": 4
    },
    {
      "source": "NATION:18",
      "target": "SUPPLIER:14",
      "verb": "HOME_OF",
      "fkColumn": "s_nationkey",
      "fkValue": 18
    },
    {
      "source": "NATION:9",
      "target": "SUPPLIER:57",
      "verb": "HOME_OF",
      "fkColumn": "s_nationkey",
      "fkValue": 9
    },
    {
      "source": "NATION:8",
      "target": "SUPPLIER:33",
      "verb": "HOME_OF",
      "fkColumn": "s_nationkey",
      "fkValue": 8
    }
  ],
  "conceptPath": [
    {
      "conceptId": "OntologyConcept/region_stu901",
      "label": "Region",
      "depth": 0,
      "viaEdge": null
    },
    {
      "conceptId": "OntologyConcept/nation_pqr678",
      "label": "Country",
      "depth": 1,
      "viaEdge": "CONTAINS"
    },
    {
      "conceptId": "OntologyConcept/supplier_jkl012",
      "label": "Supplier",
      "depth": 2,
      "viaEdge": "LOCATED_IN"
    },
    {
      "conceptId": "OntologyConcept/orderline_ghi789",
      "label": "OrderLine",
      "depth": 3,
      "viaEdge": "SUPPLIED_BY"
    }
  ],
  "resolvedConcepts": ["Supplier", "Region"],
  "sql": "SELECT s.s_name AS supplier_name,\n       n.n_name AS country,\n       SUM(l.l_extendedprice * (1 - l.l_discount)) AS total_revenue\nFROM supplier s\nJOIN nation n ON s.s_nationkey = n.n_nationkey\nJOIN region r ON n.n_regionkey = r.r_regionkey\nJOIN lineitem l ON l.l_suppkey = s.s_suppkey\nWHERE r.r_name = 'ASIA'\nGROUP BY s.s_name, n.n_name\nORDER BY total_revenue DESC\nLIMIT 10",
  "results": [
    {
      "supplier_name": "Supplier#000000086",
      "country": "CHINA",
      "total_revenue": 103872.22
    },
    {
      "supplier_name": "Supplier#000000071",
      "country": "CHINA",
      "total_revenue": 101396.78
    },
    {
      "supplier_name": "Supplier#000000014",
      "country": "JAPAN",
      "total_revenue": 99412.57
    },
    {
      "supplier_name": "Supplier#000000057",
      "country": "INDONESIA",
      "total_revenue": 96881.33
    },
    {
      "supplier_name": "Supplier#000000033",
      "country": "INDIA",
      "total_revenue": 92456.91
    }
  ],
  "scopedViews": [
    {
      "tableId": "Table/SUPPLIER",
      "tableName": "SUPPLIER",
      "measureCount": 0,
      "dimensionCount": 7,
      "relationshipCount": 1
    },
    {
      "tableId": "Table/NATION",
      "tableName": "NATION",
      "measureCount": 0,
      "dimensionCount": 4,
      "relationshipCount": 1
    },
    {
      "tableId": "Table/REGION",
      "tableName": "REGION",
      "measureCount": 0,
      "dimensionCount": 2,
      "relationshipCount": 1
    },
    {
      "tableId": "Table/LINEITEM",
      "tableName": "LINEITEM",
      "measureCount": 3,
      "dimensionCount": 8,
      "relationshipCount": 2
    }
  ],
  "reasoning": "Resolved 'suppliers' to Supplier concept and 'APAC region' to Region concept. The ontology traversal found the path: Region → Country → Supplier → OrderLine. Revenue was computed using LINEITEM's extendedPrice * (1 - discount) measure. Scoped from 7 tables down to 4: REGION, NATION, SUPPLIER, LINEITEM."
}
```

**UI state after Step 5:**

The screen splits into two panels:

**Left panel — Data Graph (redrawn):**
```
                    ┌──────────┐
                    │   ASIA   │   (Region node, red)
                    │          │
                    └────┬─────┘
            CONTAINS ╱    │      ╲ CONTAINS
                   ╱      │       ╲
          ┌──────────┐ ┌──────────┐ ┌──────────┐ ┌──────────┐
          │  CHINA   │ │ INDONESIA│ │  JAPAN   │ │  INDIA   │
          │          │ │          │ │          │ │          │
          └────┬─────┘ └────┬─────┘ └────┬─────┘ └────┬─────┘
          HOME_OF ╲       ╱       ╲       ╲       ╱
                 ╲  ╲    ╱         ╲        ╲    ╱
            ┌──────────────┐ ┌────────────┐ ┌────────────┐
            │ Supplier#86  │ │Supplier#57 │ │Supplier#14 │
            │ $103,872 rev │ │ $96,881    │ │ $99,412    │
            └──────────────┘ └────────────┘ └────────────┘
            ┌──────────────┐ ┌────────────┐
            │ Supplier#71  │ │Supplier#33 │
            │ $101,396 rev │ │ $92,456    │
            └──────────────┘ └────────────┘
```
- Region ASIA (red) at center-top
- 4 Asian countries fanning out below
- Top suppliers under each country, connected via HOME_OF edges
- Each supplier node shows name + revenue from the results
- Nodes colored by concept type: Region=red, Country=red, Supplier=amber
- Concept path breadcrumb: Region → Country → Supplier → OrderLine

**Right panel — Results Table:**

| # | Supplier | Country | Total Revenue |
|---|----------|---------|--------------|
| 1 | Supplier#000000086 | CHINA | $103,872.22 |
| 2 | Supplier#000000071 | CHINA | $101,396.78 |
| 3 | Supplier#000000014 | JAPAN | $99,412.57 |
| 4 | Supplier#000000057 | INDONESIA | $96,881.33 |
| 5 | Supplier#000000033 | INDIA | $92,456.91 |

**Collapsible SQL section:**
```sql
SELECT s.s_name AS supplier_name,
       n.n_name AS country,
       SUM(l.l_extendedprice * (1 - l.l_discount)) AS total_revenue
FROM supplier s
JOIN nation n ON s.s_nationkey = n.n_nationkey
JOIN region r ON n.n_regionkey = r.r_regionkey
JOIN lineitem l ON l.l_suppkey = s.s_suppkey
WHERE r.r_name = 'ASIA'
GROUP BY s.s_name, n.n_name
ORDER BY total_revenue DESC
LIMIT 10
```

**Reasoning card:**
> Resolved 'suppliers' to Supplier concept and 'APAC region' to Region concept. The ontology traversal found the path: Region → Country → Supplier → OrderLine. Revenue was computed using LINEITEM's extendedPrice * (1 - discount) measure. Scoped from 7 tables down to 4: REGION, NATION, SUPPLIER, LINEITEM.
