# Day 1 Study Notes: Foundations, Embeddings, Vector Search and RAG

**Course:** Enterprise GenAI for US Healthcare
**Audience:** developers and QA/test engineers who are new to building with generative AI
**Stack you will use:** Azure AI Foundry (models) · PostgreSQL + pgvector · C# (.NET 8) · React · VS Code + Claude Code
**Labs today:** Lab 0 (environment tour and setup) and Lab 1 (embeddings, pgvector and a `/api/search` endpoint)

> **How to use these notes.** Read the section **before** or **right after** the matching part of the session. Every section has: *what it is*, *why it matters*, *a worked example*, and *how it shows up in the lab*. At the end there is a glossary and a self-check quiz with answers. Nothing here replaces the slides. It explains them in more detail.

---

## Contents

1. [The big picture: three use cases and a four-day thread](#1-the-big-picture)
2. [Ground rules for healthcare data](#2-ground-rules-for-healthcare-data)
3. [Where AI fits in an existing production app](#3-where-ai-fits-in-an-existing-production-app)
4. [The six enterprise controls](#4-the-six-enterprise-controls)
5. [US healthcare requirements, translated for engineers and testers](#5-us-healthcare-requirements-translated)
6. [Cloud-neutral thinking: AWS today, Azure target](#6-cloud-neutral-thinking)
7. [Lab 0 recap: the landing zone and "no keys"](#7-lab-0-recap)
8. [Keyword search vs semantic search](#8-keyword-search-vs-semantic-search)
9. [Embeddings in depth](#9-embeddings-in-depth)
10. [Vector databases and approximate nearest neighbour](#10-vector-databases-and-approximate-nearest-neighbour)
11. [The vector store landscape and how to choose](#11-the-vector-store-landscape)
12. [Lab 1 recap: embeddings to pgvector to `/api/search`](#12-lab-1-recap)
13. [RAG: Retrieval-Augmented Generation](#13-rag)
14. [Types of RAG: the roadmap for the week](#14-types-of-rag)
15. [How RAG fails in production](#15-how-rag-fails-in-production)
16. [Glossary](#16-glossary)
17. [Self-check quiz (with answers)](#17-self-check-quiz)
18. [Common beginner mistakes](#18-common-beginner-mistakes)
19. [Before Day 2](#19-before-day-2)

---

## 1. The big picture

### 1.1 Why this course exists

Your company already runs a **live US healthcare web application** (React front end, C# .NET back end). Product teams want to add AI features **inside** that application. The goal of this course is not "learn what ChatGPT is". It is:

> **Build AI features that fit into a live healthcare application, safely, measurably and in a way you can maintain.**

### 1.2 The three use cases (UC1, UC2, UC3)

Every lab this week serves one of these. They come from the client.

| Use case | In one sentence | What a user sees |
|---|---|---|
| **UC1: Ambient notes** | A doctor-patient conversation is turned into a pre-filled clinical form | The clinician reviews and approves a form that is already filled in |
| **UC2: Appointment bot** | A patient books an appointment by chatting | The patient picks a doctor, sees available slots, confirms |
| **UC3: Coding copilot** | The system reads visit documentation and suggests billing codes | A coder sees suggested ICD-10-CM and CPT/HCPCS codes, with evidence, and missing-documentation flags |

**Important:** in this course UC1 uses **invented** conversations and **no live audio or real patients**.

**What each use case needs from Day 1 (retrieval):**

- **UC1** needs to *retrieve form fields and medical terminology* so the model can map what was said to the right field.
- **UC2** needs to *retrieve the doctor directory and booking policies*. (Live availability comes from an API call, **not** from search. See section 13.7.)
- **UC3** needs to *retrieve code sets semantically*, for example finding the right ICD-10-CM code from a plain-language description.

### 1.3 The four-day journey

| Day | Theme | You will be able to… |
|---|---|---|
| **1** | Foundations | Explain the architecture; build semantic search over codes; understand RAG |
| **2** | Advanced RAG & context | Improve retrieval with hybrid search and reranking; build a structured coding assistant; turn speech into a structured note |
| **3** | Agents & graphs | Build agents with tools and human approval; use a graph database; integrate with the existing app |
| **4** | Trust & production | Evaluate, monitor and secure AI features; understand fine-tuning, LLMOps and measuring adoption |

Day 1 is the **retrieval foundation**. Every later day depends on it, so it is worth getting right.

---

## 2. Ground rules for healthcare data

### 2.1 What is PHI?

**PHI = Protected Health Information.** It is health information that can be linked to a specific person. Names, dates of birth, addresses, phone numbers, email addresses, medical record numbers, photos, and more can all make health information identifiable.

If you work on healthcare software, **assume anything about a real patient is PHI** unless your compliance team tells you otherwise.

### 2.2 The lab rules (and why we have them)

| Lab rule | Why |
|---|---|
| **Synthetic data only.** No real PHI in prompts, repos, logs, screenshots or Claude Code sessions | Once PHI is in a prompt, a repo or a log, you have created a compliance incident |
| **ICD-10-CM is public; CPT/HCPCS is not** | ICD-10-CM codes are published by US government agencies. **CPT is copyrighted by the AMA.** We use ICD-10-CM and invented data, and do not bundle CPT descriptions |
| **No secrets in code.** Sign in with your identity; no API keys | Keys leak through Git history, screenshots and logs |
| **`CLAUDE.md` states the no-PHI rule** | Claude Code reads this file at the start of each session. It is how you give the tool standing rules |

> **The golden rule of the course:** *if it would not be allowed in production, it does not go in the lab.* Practise the way production will require.

### 2.3 The production rules we design for

| Rule | In plain words |
|---|---|
| **Minimum necessary** | Send the model only the fields it needs. If the task does not need the patient's name, do not send it |
| **BAA and US processing** | Every vendor that touches PHI must have a signed **Business Associate Agreement**, and data should stay in US regions |
| **Audit trail** | Record *who* asked, *what* was asked, *when*, *which model* answered and *which sources* were used |
| **Human approval** | A clinician approves anything that enters the patient record. AI **recommends**, humans **decide** |

---

## 3. Where AI fits in an existing production app

### 3.1 The key idea

> **AI runs as separate, governed services *behind* the app, not *inside* it.**

You do **not** rewrite your application to "become AI". The existing web app (patient and clinician UI, back end, database) stays. It simply makes new calls to AI services.

### 3.2 The picture to remember (we return to it all week)

```
┌──────────────────────────┐
│ Existing web app          │   (runs on AWS today)
│  - Patient / clinician UI │
│  - App back end + DB      │
└─────────────┬────────────┘
              │ calls
              ▼
┌──────────────────────────┐
│ AI Gateway                │   one control point:
│  auth · quotas · routing  │   who may call, how much, which model,
│  failover · central logs  │   and a single log of everything
└─────────────┬────────────┘
              ▼
┌──────────────────────────┐
│ AI services (containers)  │   UC1 Ambient notes
│  stateless                │   UC2 Booking bot
│                           │   UC3 Coding copilot
└──────┬─────────┬─────────┘
       ▼         ▼
  Foundry     Data stores
  models      Azure AI Search · Postgres + pgvector · Neo4j graph

Cross-cutting: Entra ID / OIDC · Key Vault · private networking ·
               Application Insights + Langfuse · Azure DevOps CI/CD
```

### 3.3 Reading the picture

- **The existing app is almost unchanged.** It only gains new calls to the gateway.
- **The gateway is the single control point.** Every call is authenticated, counted, routed and logged in one place. You can change the model behind it without redeploying every app.
- **AI services are stateless.** They hold no data between requests. State lives in databases. This makes them easy to scale and to replace.
- **Models and data stores sit behind the services.** Applications never talk to a model or a database directly.
- **The user still approves inside the app's own UI.** The AI only recommends.

> **Today's lab path:** you will work with the *AI service* and *data store* parts. The gateway is introduced conceptually today and appears again on Day 2.

---

## 4. The six enterprise controls

Every AI service needs the same six controls, whether the app lives on AWS or Azure.

| # | Control | What it means | What you saw / will see |
|---|---|---|---|
| 1 | **Identity** | Users and services prove who they are using **Microsoft Entra ID / OIDC** and **managed identities**. **No API keys in code.** | Lab 0: `az login`, then your code signs in as you (`DefaultAzureCredential`) |
| 2 | **Secrets** | Anything sensitive lives in **Key Vault**, with rotation. Nothing sensitive in repos or pipelines | A Key Vault exists in the shared resource group. Our labs need no secrets at all |
| 3 | **Network** | **Private endpoints**, VNet integration and controlled outbound traffic, so services are not exposed to the open internet | Explained in the tour (the training setup is simplified) |
| 4 | **Data residency** | **US regions** only; regional or **US data-zone** model deployments. **No global routing for PHI** | The models are deployed as *DataZone* (US) deployments |
| 5 | **Gateway** | **API Management**: authentication, quotas, routing, central usage logs | Day 2 |
| 6 | **Observability and delivery** | Traces with **PHI redaction**; infrastructure as code; CI/CD with **evaluation gates** | Days 3 and 4 |

### 4.1 What "no keys" means, concretely

An **API key** is a password-like string. Anyone who has it can use the service. Problems with keys: they get pasted into code, committed to Git, shared in chat and rarely rotated.

**Identity-based access** works differently:

1. You sign in (`az login`).
2. Your code asks a library (`DefaultAzureCredential`) for a short-lived **token** for the service it wants to call.
3. The service checks your **role** (for example *Cognitive Services OpenAI User*).
4. If the role allows it, the call works. If not, you get `403 Forbidden`.

The token expires in about an hour and nothing is stored in code. This is the production pattern, and it is the same pattern in every lab.

---

## 5. US healthcare requirements translated

This is **awareness**, not legal advice. Your compliance team has the final say. The point is to see what each requirement means for the people who **build and test** the system.

| Requirement | What it means for AI design | Developer action | Tester action |
|---|---|---|---|
| **HIPAA Privacy and Security Rules** | Access control, encryption and audit logging apply to AI components **and to their logs and traces** | Encrypt; restrict roles; never log PHI | Check that logs contain no PHI |
| **BAA (Business Associate Agreement)** | Every vendor that touches PHI (model host, vector store, observability tool) must be covered | Use only approved vendors | Verify the vendor list before testing with real-like data |
| **Minimum necessary** | Send only needed fields; **redact before prompts and before traces** | Build a field allow-list | Test that extra fields never reach the model |
| **US data residency** | Deploy in US regions; pick regional or US data-zone deployments | Choose the right deployment type | Verify the region of each resource |
| **Auditability** | Record who asked, model version, sources, and what was returned | Write audit records | Check that a given answer can be traced back |
| **Human oversight** | A clinician approves anything that enters the patient record | Build review/approve screens | Test that nothing is saved without approval |

> *Architecture supports compliance; it does not replace your compliance team's review.*

---

## 6. Cloud-neutral thinking

The client runs on **AWS today** and plans to move to **Azure**. Our labs use Azure because it is the target and the trainer controls it. The **patterns** are the same on both clouds, so learn the pattern once.

| Capability | Azure (lab platform) | AWS equivalent |
|---|---|---|
| Model hosting | Azure AI Foundry (Azure OpenAI, model catalog) | Amazon Bedrock |
| Search and vectors | Azure AI Search | Amazon OpenSearch Service |
| Relational + vectors | Azure Database for PostgreSQL + pgvector | RDS / Aurora PostgreSQL + pgvector |
| AI gateway | Azure API Management | Amazon API Gateway + a routing layer |
| Identity | Microsoft Entra ID, managed identities | IAM, IAM Identity Center |
| Secrets | Azure Key Vault | AWS Secrets Manager |
| Speech-to-text | Azure AI Speech | Amazon Transcribe |
| Observability | Application Insights, Azure Monitor | CloudWatch, X-Ray |

**Migration tip:** a **hybrid period** is normal. An app still hosted on AWS can call Azure AI services through the gateway. You do not need to move everything at once.

---

## 7. Lab 0 recap

![Lab 0 architecture](diagrams/lab-0-architecture.svg)

### 7.1 What the instructor showed

Your instructor toured the **landing zone**: the set of Azure resources prepared for you. You did not create anything.

| Resource | Role in the labs |
|---|---|
| **Resource group** (team and shared) | A folder that holds related Azure resources. Some are per team, some are shared by everyone |
| **Foundry account and project** | Where the **chat** and **embeddings** models are deployed |
| **Deployments** named `chat` and `embeddings` | Your code refers to a model by its *deployment name*, not by the model's long name |
| **PostgreSQL flexible server** with pgvector | Stores vectors (Lab 1) |
| **Azure AI Search** | Managed search service (Lab 2) |
| **Azure AI Speech** | Speech to text and text to speech (Lab 4) |
| **Application Insights / Log Analytics** | Monitoring (Day 4) |
| **Key Vault** | Secrets. Our labs need none |
| **Access control (IAM)** | Roles that let your sign-in call the models and databases |

### 7.2 What you did

1. Installed/verified .NET 8, Node 20, Git, Azure CLI, VS Code extensions.
2. `az login` with your lab account.
3. Opened the project in VS Code and filled in `appsettings.Local.json` from your values sheet.
4. Created a **`CLAUDE.md`** file with project rules.
5. Used Claude Code to write a small **smoke test** (`tools/CheckEnv`) that checks four things: chat call, embeddings call, database connection, Search connection.

### 7.3 Why `CLAUDE.md` matters

Claude Code starts each session with no memory. `CLAUDE.md` is the **standing instructions** it reads first. Put in it: what the project is, how to build and run, **what never to do** (no PHI, no keys, no secrets in files), and coding conventions. Good habit: keep it short and specific, and update it when you find Claude Code repeating a mistake.

### 7.4 Claude Code is the *build* tool; Foundry hosts the *application's* models

Two different things use language models in this course:

- **Claude Code** helps **you write code**.
- **Foundry models** (`chat`, `embeddings`) are called **by your application** at runtime.

Do not mix them up. You will review everything Claude Code writes. **You own the code and the tests.**

---

## 8. Keyword search vs semantic search

### 8.1 The problem

Clinicians describe things in **plain language**. Code sets use **formal terms**.

| A clinician types | The code set says |
|---|---|
| "heart attack" | "Acute myocardial infarction" |
| "high blood sugar" | "Hyperglycemia" / "Type 2 diabetes mellitus with hyperglycemia" |
| "burning when urinating" | "Urinary tract infection" |

### 8.2 Two kinds of search

| | **Keyword search** (BM25, SQL `LIKE`) | **Semantic (vector) search** |
|---|---|---|
| Matches | Exact words and phrases | **Meaning** |
| Strong for | IDs, codes, exact drug names | Paraphrase, plain-language queries |
| Weak for | Synonyms, abbreviations, paraphrase | Exact IDs, rare terms, **negation** |

**Same query, two results:**

```
query:    "heart attack"
keyword:  0 hits  (the corpus only says "myocardial infarction")
semantic: I21.9  Acute myocardial infarction, unspecified
```

> **In production use both together.** That is **hybrid search**, which you build on Day 2 (Lab 2).

### 8.3 What is BM25? (a short explanation)

**BM25** is the classic keyword-ranking formula used by search engines. It scores a document higher when:

- the query words appear **more often** in the document, but with diminishing returns,
- the words are **rare** across all documents (rare words are more informative than "the"),
- the document is **not unusually long**.

It does not understand meaning. It only counts and weighs words. That is why it is excellent for exact tokens like `E11.9` or `metformin` and poor at synonyms.

---

## 9. Embeddings in depth

### 9.1 What is an embedding?

> **An embedding is a list of numbers (a vector) that represents the meaning of a piece of text. Texts with similar meaning get vectors that are close together.**

You send text to an **embeddings model**. You get back, for example, 1536 numbers. That is all.

```
embed("chest pain on exertion")  →  [0.012, -0.044, 0.087, ... ]   (1536 numbers)
```

Our model is **text-embedding-3-small**, which returns **1536** numbers. Other models return 384 to 3072.

### 9.2 The "map of meaning" picture

Imagine a map where each phrase is a dot. Phrases with similar meaning sit close together:

```
        angina pectoris ● ● chest pain on exertion
                     ● myocardial infarction

   hyperglycemia ●  ● type 2 diabetes
                       ● HbA1c

            asthma ● ● wheezing
                  ● COPD
```

Real embeddings live in **hundreds or thousands of dimensions**, not 2. The 2-D map is only a picture to build intuition. The database does the maths in all 1536 dimensions.

### 9.3 Measuring "close": cosine similarity (with a tiny worked example)

The most common measure is **cosine similarity**. It measures the **angle** between two vectors, ignoring their length.

- **1** = same direction (very similar)
- **0** = unrelated
- **-1** = opposite

**Toy example in 3 dimensions** (real ones have 1536):

| Phrase | Vector |
|---|---|
| "heart attack" | `[0.9, 0.1, 0.0]` |
| "myocardial infarction" | `[0.8, 0.2, 0.1]` |
| "broken ankle" | `[0.0, 0.1, 0.9]` |

Cosine similarity = (a · b) / (|a| × |b|).

- heart attack vs myocardial infarction:
  dot = 0.9×0.8 + 0.1×0.2 + 0.0×0.1 = 0.74
  |a| = √(0.81+0.01) = 0.906, |b| = √(0.64+0.04+0.01) = 0.831
  cosine = 0.74 / (0.906 × 0.831) ≈ **0.98** → very close
- heart attack vs broken ankle:
  dot = 0 + 0.01 + 0 = 0.01
  cosine = 0.01 / (0.906 × 0.906) ≈ **0.01** → unrelated

**Cosine distance = 1 − cosine similarity.** pgvector's operator `<=>` returns **cosine distance**, so **smaller = more similar**. In your API the score you return is `1 - distance`, so **bigger = more similar**.

### 9.4 Five decisions about embeddings

| Decision | Options | Guidance |
|---|---|---|
| **Model** | General-purpose (e.g. `text-embedding-3` family) or biomedical-tuned (e.g. MedCPT) | Start general; **benchmark on your own test queries** |
| **Dimensions** | 384 to 3072 (some models can be shortened) | More dimensions: potentially better recall, but more storage and slower search |
| **Similarity metric** | Cosine, dot product, Euclidean | Use the one the model was trained for; **cosine** is the common default |
| **Query vs document** | Symmetric or asymmetric models | Some models expect different prefixes for queries and for documents |
| **Versioning** | Store the model ID and version with each vector | **Changing the model means re-embedding everything.** Vectors from different models cannot be compared |

> **Rule of thumb:** choose with a test set of **real clinical phrasing**, not with demo sentences.

### 9.5 Pitfalls with clinical text (these become your first test cases)

| Pitfall | Example | What to do |
|---|---|---|
| **Abbreviations** | `MI`, `SOB`, `HTN`, local shorthand. `MI` can mean myocardial infarction *or* mitral insufficiency | Expand during ingestion; keep the original |
| **Negation** | "No chest pain" may land **close to** "chest pain" | Write negation tests; use hybrid search and rerankers |
| **Plain language vs code descriptors** | Clinicians write narrative; codes use formal terms | Test both directions |
| **Model drift** | A new embedding model silently changes rankings | Version your vectors; re-run your test set whenever the model changes |

> **Why negation is hard:** an embedding captures the *topic* of a sentence (chest pain) more strongly than the small word "no". The vector for "no chest pain" is often near "chest pain". A vector database cannot fix that. Detect negation in later steps (reranking, prompts, tests).

### 9.6 What embeddings are *not*

- They do **not** know facts or truth. They measure **topical closeness**.
- They are **not reversible** in a practical sense, but they are **still derived from the text**. If the text is PHI, treat the vectors as PHI too.
- They are **model-specific**. Never mix vectors from different models in one index.

---

## 10. Vector databases and approximate nearest neighbour

### 10.1 Why we need special indexes

To find the closest vectors, the simple way is to compare the query vector with **every** stored vector. That is **exact (brute-force) search**. It has perfect recall but gets slow as data grows. For 61 codes it is instant; for 50 million chunks it is not.

**ANN (Approximate Nearest Neighbour)** indexes give up a little accuracy for a lot of speed.

| Index | How it works | Strengths | Trade-offs |
|---|---|---|---|
| **Exact (brute force)** | Compare the query with every vector | Perfect recall; simple | Slow when data is large |
| **HNSW** (Hierarchical Navigable Small World) | A layered graph of neighbours; the search "walks" the graph towards the closest vectors | Fast queries, high recall; the most common default | Uses a lot of memory; slower to build |
| **IVF** (Inverted File) | Split vectors into clusters; search only the nearest few clusters | Lower memory | Needs training and tuning (`probes`) |

**Always a three-way trade:** *recall* vs *latency* vs *memory*. ANN indexes are **tuned, measured and versioned** like any other production dependency.

### 10.2 What "recall" means here

If the true top-5 nearest neighbours are `A B C D E` and the index returns `A B C D F`, recall is 4/5 = 80%. A good HNSW setup typically reaches high recall, but you should **measure** it, not assume it.

### 10.3 The four-step lifecycle of a vector search

```
1. Embed the query  →  2. Filter by metadata / permissions  →  3. ANN search  →  4. Top-k results with scores
```

The same four steps apply in **every** vector store. pgvector just makes them visible in SQL:

```sql
-- one-time setup
CREATE EXTENSION IF NOT EXISTS vector;

CREATE TABLE icd10_codes (
  code        text PRIMARY KEY,
  description text NOT NULL,
  embedding   vector(1536)          -- a column that stores 1536 numbers
);

CREATE INDEX ON icd10_codes
  USING hnsw (embedding vector_cosine_ops);   -- the ANN index, tuned for cosine

-- every query: @q is the embedded question
SELECT code, description, 1 - (embedding <=> @q) AS score
FROM icd10_codes
ORDER BY embedding <=> @q            -- closest first
LIMIT 5;                             -- top-k
```

**Reading it line by line:**

- `vector(1536)`: the column type. The number **must match** your embedding model's dimensions.
- `hnsw ... vector_cosine_ops`: build an HNSW index that uses **cosine** distance. Your query operator must match the index (`<=>` for cosine).
- `ORDER BY embedding <=> @q LIMIT 5`: "give me the 5 closest".
- `@q` is a **parameter**. **Never** build SQL by pasting text into the string (SQL injection).

Other pgvector operators: `<->` Euclidean distance, `<#>` negative inner product.

### 10.4 What a production vector store also needs

- A **vector column and extension**.
- An **ANN index tuned for recall**.
- **Metadata columns for filters** (for example chapter, facility, tenant).
- **Row-level permissions** where required, so users only retrieve what they may see.

---

## 11. The vector store landscape

**Pick for your constraints, not for popularity.**

| Option | Type | Choose it when… | Watch out for |
|---|---|---|---|
| **pgvector** | Postgres extension | Your data is already in Postgres; you need SQL joins and transactions | Tuning at very large scale |
| **Azure AI Search** | Managed search service | You need hybrid search, semantic ranking, enterprise security | Azure-specific; cost at scale |
| **OpenSearch** | Search engine | AWS estates; hybrid search plus analytics | Operating clusters |
| **Pinecone** | Managed vector SaaS | Fast start, serverless scale | External SaaS: needs BAA and residency review |
| **Qdrant** | Open-source vector DB | Rich filtering, self-hosted control | You operate it |
| **Weaviate** | Open-source vector DB | Built-in modules, hybrid search | You operate it |
| **FAISS** | A library, not a database | Local experiments and benchmarks | No persistence, security or serving |
| **Neo4j** | Graph DB with vector index | Relationships plus vectors (GraphRAG, Day 3) | Not a general-purpose vector store |

### 11.1 Six questions to ask before committing

1. **Where does the data live?** Already in Postgres? Start there.
2. **Do you need hybrid search?** Keyword + vector + reranking favours a search service.
3. **Scale and growth?** Number of vectors, queries per second, how often data changes.
4. **Security and residency?** BAA, US region, private networking, role-based access.
5. **Who operates it?** A managed service, or a cluster your team runs?
6. **Cost model?** Storage, compute, per-query and data-transfer costs.

**Our lab path:** **pgvector on Day 1**, **Azure AI Search for hybrid on Day 2**. Both have direct AWS counterparts (Aurora/RDS pgvector and OpenSearch), so the learning carries over.

### 11.2 Decision habit: the ADR

An **ADR (Architecture Decision Record)** is a short document that records a decision, the options considered and the trade-offs. Writing one for your vector-store choice means the decision survives scrutiny six months later.

Template:

```
Title:       Use pgvector for ICD-10 retrieval
Status:      Accepted
Context:     Data already in Postgres; < 1M vectors; need SQL joins.
Options:     pgvector, Azure AI Search, OpenSearch
Decision:    pgvector now; revisit if hybrid/semantic ranking is required.
Consequences: Simple operations; we own tuning; hybrid needs extra work.
```

---

## 12. Lab 1 recap

**Goal:** embed 61 ICD-10-CM codes, store them in PostgreSQL with pgvector, build a `/api/search` endpoint, and **measure** how good it is.

![Lab 1 architecture](diagrams/lab-1-architecture.svg)

### 12.1 The path you built

```
data/icd10_sample.csv
      │  tools/Ingest (C#):  text → embeddings model → vector(1536) → INSERT ... ON CONFLICT
      ▼
PostgreSQL (your own schema, e.g. u07)
      │  src/Lab.Api:  GET /api/search?q=...&k=5   (embed query → SELECT ... ORDER BY embedding <=> @q)
      ▼
tests/Lab.Search.Tests:  20 golden queries → hit@1, hit@3
```

![Lab 1 search request sequence](diagrams/lab-1-search-sequence.svg)

### 12.2 Key ideas from the lab

| Idea | Why it matters |
|---|---|
| **What text you embed** is `"<code>: <description>"` | The text you embed decides what the vector means. Adding the code lets the model use it too |
| **Batches of 16 and retry on 429** | Embedding APIs have **rate limits** (tokens per minute). A `429` means "slow down". Retry with a delay |
| **Parameterised SQL** | Protects against SQL injection |
| **Maximum Pool Size = 5** | 45 people share one small database. Large connection pools exhaust it |
| **Entra token as the database password** | No password in code. The token expires, so the data source refreshes it (`UsePeriodicPasswordProvider`) |
| **Do not log the query text** | A search query in a real system could contain PHI |

### 12.3 The golden set and hit@k

A **golden set** is a list of questions with the **known correct answer**. You run them through the system and **count**.

- **hit@1**: how often the correct code is the **first** result.
- **hit@3**: how often it is in the **first three** results.

Example with 5 queries:

| Query | Expected | Results (top 3) | hit@1 | hit@3 |
|---|---|---|---|---|
| "high blood pressure" | I10 | I10, R03.0, I50.9 | ✔ | ✔ |
| "fainting spell" | R55 | R42, R55, G43.909 | ✘ | ✔ |
| "sugar disease" | E11.9 | E11.65, E11.9, R73.03 | ✘ | ✔ |
| "hurts when I breathe" | R07.9 | R06.02, R05.9, J20.9 | ✘ | ✘ |
| "sleep apnea" | G47.33 | G47.33, … | ✔ | ✔ |

hit@1 = 2/5 = 40%, hit@3 = 4/5 = 80%.

**Why measure?** "It looks good" is an opinion. A number you can re-run is evidence. This is the habit that Day 4 (evaluation and CI gates) builds on.

### 12.4 Things to remember from the lab

- A vector search **always returns something**, even for nonsense. A confident-looking wrong answer is dangerous in healthcare. Day 2 introduces **thresholds** and abstaining.
- A missed query is data. Ask: *is it a retrieval problem, a data problem, or a bad test?*
- Developer track and QA track use the **same system**. Developers build; QA builds the **ruler** that measures it.

---

## 13. RAG

### 13.1 What is RAG?

**RAG = Retrieval-Augmented Generation.** Instead of asking a model to answer from memory, you:

1. **Retrieve** relevant information from your own data.
2. **Augment** the prompt by putting that information in it.
3. **Generate** the answer, based on what you supplied.

**Analogy:** an *open-book exam*. The model does not need to memorise your code sets or policies. You hand it the right pages for each question.

### 13.2 Why RAG for healthcare?

|  | Prompting only | **RAG** | Fine-tuning |
|---|---|---|---|
| Updating knowledge | Edit the prompt | **Re-index the documents** | Retrain the model |
| Traceability | None | **Cites retrieved sources** | Opaque |
| Data exposure | Whatever you paste in | **Controlled by retrieval permissions** | Baked into the model weights |
| Effort and cost | Lowest | Moderate | Highest |
| Best for | Stable behaviour and format | **Grounded answers over changing knowledge** | Style or task specialisation |

Code sets, policies and formularies **change often**, and answers must be **traceable**. So the healthcare default is **RAG**: ground answers in retrieved, permissioned, citable sources. Fine-tuning is covered conceptually on Day 4.

### 13.3 The RAG pipeline: ingest once, query every time

```
INGESTION (offline, repeatable, versioned)
  Parse documents → Chunk → Embed → Index with metadata

QUERY (online, every request)
  Question → Retrieve top-k → Augment the prompt → Generate → Cite and validate
```

> **Quality is decided mostly in ingestion and retrieval, not in the model.** If the right passage is never retrieved, the best model cannot answer correctly. Each stage is a place to **measure, log and improve**.

Ingestion is also where **PHI redaction** happens, and it should be **versioned and repeatable** so you can rebuild the index.

### 13.4 Chunking: where retrieval quality starts

A **chunk** is the unit you **retrieve, cite and pay for**. Documents are split into chunks before embedding.

| Strategy | How it works | Good for | Risk |
|---|---|---|---|
| **Fixed size + overlap** | N tokens per chunk with a small overlap | Quick baselines | Cuts mid-sentence or mid-section |
| **Semantic** | Split where meaning shifts | Narrative text | More expensive; uneven sizes |
| **Structure-aware** | Split by headings (SOAP: **S**ubjective, **O**bjective, **A**ssessment, **P**lan) | Clinical notes, guidelines | Needs reliable parsing |

**Structure-aware chunking is the right default for clinical notes**, because the SOAP sections carry meaning (the Assessment is where diagnoses live).

A chunk with metadata:

```json
{
  "section": "Assessment",
  "visit_id": "V-1042",
  "text": "Type 2 diabetes, poorly controlled ...",
  "source": "note_v3.pdf#p2",
  "version": 3
}
```

Rules of thumb:

- Keep **source, section and version** metadata.
- Treat **chunk size as a setting to measure**, not a belief.
- **Never mix patients in one chunk.** A chunk containing two patients can leak one patient's data into another's answer.

> **SOAP refresher:** **S**ubjective (what the patient says), **O**bjective (what the clinician measures and observes), **A**ssessment (diagnosis/impression), **P**lan (what will be done).

### 13.5 Grounding, citations and abstention

**Grounding** means the model must answer **only from the supplied context**.

A grounded prompt skeleton:

```
SYSTEM: You are a clinical documentation assistant.
Answer ONLY from the CONTEXT below.
Cite sources as [S1], [S2].
If the context is insufficient, reply "Insufficient evidence" and list what is missing.

CONTEXT:
[S1] ICD-10-CM I21.9 Acute myocardial infarction, unspecified
[S2] Visit note, Assessment: "..."

QUESTION: {question}
```

Three protections:

| Protection | Meaning |
|---|---|
| **Citations** | Every claim traces back to a retrieved source |
| **Abstention** | "Not enough evidence" beats guessing. In healthcare, a wrong confident answer is worse than no answer |
| **Validation** | **In code**, check that every cited ID was actually in the retrieved set. Reject the answer otherwise (this catches **fake citations**) |

> Day 2 covers prompt design in depth. This is only a skeleton.

### 13.6 Putting it together with a tiny example

Question: *"Which code for heartburn after meals, worse lying down?"*

1. **Embed** the question.
2. **Retrieve** top-3: `K21.9 GERD without esophagitis`, `R10.9 Abdominal pain`, `R07.9 Chest pain`.
3. **Augment**: build a prompt with those three labelled `[S1]..[S3]`.
4. **Generate**: "K21.9 [S1] fits: heartburn after meals, worse lying down."
5. **Validate**: `S1` is in the retrieved set → accept. If the model had cited `[S7]`, reject.

### 13.7 Not everything is RAG

**Live availability** of appointment slots must come from a **scheduling API call (a tool)**, not from a search index that may be **stale**. Use RAG for **knowledge that changes slowly** (policies, doctor profiles, codes). Use tools/APIs for **live facts**. You revisit this on Day 3 when you build the booking agent.

---

## 14. Types of RAG

Each step adds capability **and** cost and complexity. **Add them only when evaluation shows the need.**

| Type | What changes | Typical use | Covered |
|---|---|---|---|
| **Naive RAG** | Retrieve top-k and put it in the prompt | Prototypes | Day 1 |
| **Advanced RAG** | Hybrid search, reranking, query rewriting, compression | Production baseline | Day 2 |
| **Modular RAG** | Pluggable retrievers, routers and tools | Several data sources | Days 2-3 |
| **Corrective RAG** | Grade the results; re-retrieve or abstain | Accuracy-critical answers | Day 3 |
| **Agentic RAG** | An agent decides **when and what** to retrieve | Multi-step questions | Day 3 |
| **GraphRAG** | Follow relationships between entities | Codes, modifiers, multi-hop questions | Day 3 |
| **Multimodal RAG** | Text plus images, audio and documents | Scans, forms, reports | Day 3 demo |

> **Resist the urge to start with the fanciest variant.** Naive RAG with good chunking often beats agentic RAG with bad chunking.

### 14.1 RAG in our three use cases

| Use case | What we retrieve | Source | Main risk |
|---|---|---|---|
| **UC1** Ambient documentation | Form fields, clinical terminology, prior-visit context | Medical dataset, form schema, permissioned patient record | Wrong field mapping; PHI leakage |
| **UC2** Appointment bot | Doctors, specialties, booking policies | Directory, FAQ documents (slots via API) | Wrong patient or slot; **prompt injection** |
| **UC3** Coding copilot | ICD-10-CM, CPT/HCPCS, modifier and edit rules | Code sets, CMS correct-coding edits, guidelines | Invalid combinations; outdated code sets |

---

## 15. How RAG fails in production

**Name the failure, then you can test for it.** Each of these becomes a test category on Day 4.

| Failure | What happens | Fix |
|---|---|---|
| **Retrieval miss** | The right passage exists but is not returned | Hybrid search, query rewriting |
| **Wrong chunk** | Right document, wrong section | Structure-aware chunking |
| **Stale index** | Answers use old code sets or policies | Versioned re-indexing |
| **Permission leak** | Retrieval ignores *who* is asking | **Filter on permissions inside the search** |
| **Fake citation** | The answer cites a source that was never retrieved | Validate citations in code |
| **Context overload** | Too many chunks dilute the answer and raise cost | Rerank and compress |

**QA exercise:** pick two failures and write one test idea for each. Example: *Permission leak* → "log in as user from facility A; assert that no chunk from facility B ever appears."

---

## 16. Glossary

| Term | Meaning |
|---|---|
| **ADR** | Architecture Decision Record. A short document capturing a design decision and its trade-offs |
| **ANN** | Approximate Nearest Neighbour. Fast, slightly approximate vector search |
| **BAA** | Business Associate Agreement. A contract required when a vendor handles PHI |
| **BM25** | Classic keyword-ranking formula |
| **Chunk** | A piece of a document: the unit that is embedded, retrieved and cited |
| **Cosine similarity / distance** | Angle-based closeness of two vectors. Distance = 1 − similarity |
| **DefaultAzureCredential** | A .NET class that finds your Azure sign-in and gets tokens |
| **Deployment (Foundry)** | A named, running copy of a model that your code calls |
| **Dimension** | The length of an embedding vector (1536 for our model) |
| **Embedding** | A vector of numbers representing the meaning of text |
| **Entra ID** | Microsoft's identity service (formerly Azure Active Directory) |
| **Golden set** | Test questions with known correct answers |
| **Grounding** | Forcing the model to answer from supplied sources only |
| **HIPAA** | US law that protects health information (Privacy Rule and Security Rule) |
| **HNSW** | A graph-based ANN index. The common default |
| **hit@k** | Share of queries where the correct answer is in the top k results |
| **ICD-10-CM** | US diagnosis coding system (public) |
| **CPT / HCPCS** | Procedure and supply coding systems. **CPT is AMA-copyrighted** |
| **Managed identity** | An identity that Azure gives to a service so it needs no password |
| **PHI** | Protected Health Information |
| **pgvector** | PostgreSQL extension for storing and searching vectors |
| **RAG** | Retrieval-Augmented Generation |
| **Rate limit / HTTP 429** | The service says "too many requests; wait and retry" |
| **SOAP note** | Subjective, Objective, Assessment, Plan |
| **Token** | (1) A short-lived sign-in credential; (2) a piece of text (about ¾ of a word) that models count and charge for. The meaning depends on context |
| **Vector** | An ordered list of numbers |

---

## 17. Self-check quiz

Try to answer **before** looking at the answers.

1. In one sentence, what is an embedding?
2. Why does searching "heart attack" with keyword search find nothing in a code set that says "myocardial infarction"?
3. In pgvector, what does `<=>` return, and does a smaller value mean more or less similar?
4. Why must the `vector(1536)` column size match the model?
5. Name two weaknesses of vector search.
6. Why is there a Key Vault if our labs use no keys?
7. What does "minimum necessary" mean for a prompt?
8. A search returns `A B C D F`, but the true nearest neighbours are `A B C D E`. What is the recall?
9. Why do we say "never mix patients in one chunk"?
10. Why should live appointment slots **not** come from a vector index?
11. What is a "fake citation" and how do you defend against it?
12. If you switch to a different embedding model, what must you do?

<details>
<summary><b>Answers</b></summary>

1. A list of numbers that represents the meaning of text, so similar meanings are close together.
2. Keyword search matches **words**. The words "heart attack" never appear, so there is nothing to match. Semantic search matches **meaning**.
3. Cosine **distance**. **Smaller** means **more** similar.
4. The database stores vectors of fixed length, and the query vector must have the same number of dimensions as the stored ones.
5. Exact IDs and rare terms; negation (also: abbreviations, always returning *something*).
6. Real systems need secrets sometimes (for example third-party credentials). The lab shows the pattern: secrets live in Key Vault and are not in code. Our labs happen to need none.
7. Send the model only the fields it needs for that task, and redact the rest before the prompt and before any trace or log.
8. 4 of 5 = **80%**.
9. A chunk with two patients can leak one patient's information into another patient's answer.
10. An index can be **stale**. Live availability must come from a **scheduling API call**.
11. The model cites a source that was never retrieved. Defend by validating, **in code**, that every cited ID is in the retrieved set.
12. **Re-embed everything** and re-run your test set. Vectors from different models are not comparable.

</details>

---

## 18. Common beginner mistakes

| Mistake | Why it hurts | Do this instead |
|---|---|---|
| Putting keys or passwords in code or `appsettings.json` | They get committed and leaked | Use `az login` and `DefaultAzureCredential`. Keep `appsettings.Local.json` git-ignored |
| Using real patient text to "test quickly" | Creates a compliance incident | Invent data; keep to the synthetic files |
| Building SQL by joining strings | SQL injection | Always use parameters (`@q`) |
| Assuming "looks right" means "works" | You will not notice regressions | Use a golden set and numbers |
| Trusting Claude Code output without reading it | You own the code and the bugs | Read, run, test, then commit |
| Using a huge connection pool on a shared database | Exhausts the server for everyone | Keep `Maximum Pool Size=5` |
| Mixing embedding models in one table | Distances become meaningless | One model per index; record the model ID |
| Embedding secrets or PHI | Vectors still carry the information | Redact before embedding |
| Starting with the fanciest RAG type | Complexity before need | Start naive, measure, then add |

---

## 19. Before Day 2

- [ ] Keep your **Lab 1 code** and the **golden queries** (`data/golden_queries.json`). Day 2 reuses them.
- [ ] Confirm `az login` works and your `appsettings.Local.json` is correct.
- [ ] Run `git pull` to get the Day 2 data files and prompts.
- [ ] Skim these notes' sections 8 to 10 again, especially **hit@k**, **negation** and **HNSW**.

**Tomorrow:** hybrid search and reranking, a structured coding assistant with Semantic Kernel, prompt and context design, model routing, and speech-to-text for UC1.
