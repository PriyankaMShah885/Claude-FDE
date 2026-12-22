# Lab 2: Better retrieval: keyword, hybrid and Azure AI Search

| | |
|---|---|
| **Day / Duration** | Day 2 · 45 minutes (Parts 6 and 7 are stretch) |
| **Format** | Guided, hands-on. Same project and same database schema as Lab 1. |
| **You will use** | VS Code, Claude Code, C# (.NET 8), PostgreSQL (full-text search and pgvector), Azure AI Search, xUnit, React |
| **You will produce** | (1) a measurement tool that scores **every** search mode on 42 queries, (2) keyword and hybrid search in PostgreSQL, (3) an Azure AI Search index with vector, hybrid and semantic-ranker modes, (4) a comparison table you can explain |
| **Builds on** | Lab 1 (`icd10_codes` is loaded in your schema and `/api/search` works) |

---

## 1. What you are building

In Lab 1 you saw that vector search is good at **meaning** ("burning when urinating" finds the urinary tract infection code). It can be weak at other things:

| Query type | Example | Why vector search can struggle |
|---|---|---|
| Exact code | `E11.9` | A code is just a short token. Its "meaning" is thin. |
| Abbreviation | `HTN`, `COPD`, `OSA` | The model may not link a short abbreviation to the right code. |
| Near neighbours | "enlarged prostate **with** urinary symptoms" vs "**without**" | The two codes are almost the same in meaning. |

A **keyword** search is the opposite: great at exact tokens, weak at meaning. **Hybrid search** runs both and merges the results. A **re-ranker** then reorders the top results with a stronger model.

```
                ┌──► keyword search ──┐
query ──► split │                     ├──► merge (RRF) ──► optional re-ranker ──► top results
                └──► vector search  ──┘
```

You will build each mode and **measure them all on the same 42 queries**. The point of this lab is not "hybrid is best". The point is **"I can show which mode is best for which kind of query, with numbers."**

> **Reminder:** synthetic or public data only. No keys, tokens or passwords in any file.

### Architecture at a glance

![Lab 2 architecture: one endpoint, six retrieval modes, Postgres and Azure AI Search](docs/diagrams/lab-2-architecture.svg)

The `mode` parameter picks the path. Purple modes run in PostgreSQL. Green modes run in Azure AI Search. The test project sends the same 42 queries through every mode.

## 2. Learning objectives

By the end you can:

- Explain the difference between keyword, vector, hybrid and re-ranked search.
- Add PostgreSQL full-text search (`tsvector` and a GIN index) next to pgvector.
- Merge two ranked lists with **Reciprocal Rank Fusion (RRF)**.
- Create an Azure AI Search index with a vector field and a semantic configuration, from C#.
- Read a per-category comparison table and choose a mode for a product.
- Explain why a **score threshold** is needed so the system can say "no good match".

## 3. Before you start (3 minutes)

- [ ] Lab 1 works: `/api/search?q=burning%20when%20urinating&k=3` returns N39.0 first.
- [ ] `az account show` shows your lab email (run `az login` again if not).
- [ ] Your settings file has the `Search` section filled in: `Endpoint` and `IndexPrefix` (for example `team07`).
- [ ] The new data files are in your folder: `data/retrieval_queries.json`, `data/nonsense_queries.json`, `data/abbreviations.json`. If not, run `git pull`.
- [ ] Claude Code is open in the project folder. Run `/clear` first.

> **Team note:** the three people in your team share **one** Azure AI Search index. In Part 4, creating the index and loading it is safe to repeat. If a teammate already did it, your run just updates the same documents.

> **Rules for this lab**
> - Use **parameterised SQL** only.
> - Keep connection pools **small** (maximum 5).
> - Do not log query text (only its length and the number of results).
> - Do not paste keys or tokens anywhere.

---

## Part 1: Build the measuring tool first (8 minutes)

Good engineers build the **ruler before the changes**. You will add modes one at a time and watch the numbers.

### 1.1 Look at the queries

Open `data/retrieval_queries.json`. Each item has an `id`, a `category`, a `query` and the `expected` code(s). Categories: `paraphrase` (12), `exact_code` (8), `abbreviation` (14), `specific` (8).

Ask Claude Code (read-only):

```text
Read data/retrieval_queries.json without changing anything. Give me a table of how many queries
are in each category, and show 2 examples from each category. Which category do you expect
vector search to do worst on, and why? One sentence.
```

> Write your **guess** here: vector search will be worst on: ____________________

### 1.2 Make `/api/search` accept a `mode`

```text
Change GET /api/search in src/Lab.Api to accept an optional query parameter mode.
Allowed values: vector, keyword, hybrid, azure-vector, azure-hybrid, azure-semantic.
Default is vector, which keeps today's behaviour. For now, implement only vector.
For any other value return 501 with a short message "mode not implemented yet".
For an unknown value return 400.
Refactor so each mode is a method in a class SearchService (src/Lab.Api/Services/SearchService.cs)
registered in dependency injection. The endpoint only validates input and calls SearchService.
Return JSON: [{code, description, score}]. Keep everything else the same.
```

Approve and run `dotnet build`. It should say `Build succeeded`.

### 1.3 Ask Claude Code for the comparison test

```text
Create an xUnit test project tests/Lab.Retrieval.Tests (net8.0) and add it to Lab.sln.
It reads data/retrieval_queries.json (find the repo root by walking up from the test base directory).
For each mode in the environment variable SEARCH_MODES (comma separated, default "vector"),
for each query, call GET {SEARCH_BASE_URL}/api/search?q=...&k=5&mode=... (SEARCH_BASE_URL default http://localhost:5080).
Skip a mode (do not fail) if the API returns 501.
Compute for each mode, overall and per category: hit@1, hit@3 and MRR
(MRR = average of 1/rank of the first expected code, or 0 if it is not in the top 5).
Also measure the average latency in milliseconds per call.
Print a table with one row per mode per category, and also write it as Markdown to out/retrieval-report.md
(create the out folder; it is git-ignored). Add a short list of the queries that missed at k=3.
Add one test that fails if any API call returns a status other than 200 or 501.
Do not print secrets.
```

### 1.4 Run the baseline

Terminal 1 (leave running):

```bash
dotnet run --project src/Lab.Api
```

Terminal 2:

```bash
dotnet test tests/Lab.Retrieval.Tests --logger "console;verbosity=detailed"
```

Open `out/retrieval-report.md` (click it in the Explorer panel). It is much easier to read than the terminal.

> **Checkpoint:** you have a baseline row for **vector**. Copy your numbers into the table in Part 5 now. Was your guess in 1.1 right?

---

## Part 2: Keyword search in PostgreSQL (7 minutes)

### 2.1 Add full-text search to your table

```text
Add a keyword mode to SearchService using PostgreSQL full-text search on the icd10_codes table.
1. At startup of the API (idempotent, safe to run many times) execute:
   ALTER TABLE icd10_codes ADD COLUMN IF NOT EXISTS description_tsv tsvector
     GENERATED ALWAYS AS (to_tsvector('english', code || ' ' || description)) STORED;
   CREATE INDEX IF NOT EXISTS icd10_codes_tsv_idx ON icd10_codes USING GIN (description_tsv);
2. mode=keyword runs a parameterised query using websearch_to_tsquery('english', @q), ranked by
   ts_rank_cd, descending. Also treat an exact, case-insensitive match on code as rank 1.
   Return the same JSON shape: [{code, description, score}].
3. Never build SQL by string concatenation.
```

Approve. Rebuild and restart the API (press `Ctrl+C` in Terminal 1, then run it again).

### 2.2 Try it

```bash
curl "http://localhost:5080/api/search?q=E11.9&k=3&mode=keyword"
curl "http://localhost:5080/api/search?q=E11.9&k=3&mode=vector"
curl "http://localhost:5080/api/search?q=burning%20when%20urinating&k=3&mode=keyword"
```

> **Windows PowerShell:** use `curl.exe`.

Look at the three answers. Which mode found the exact code? Which found the meaning?

### 2.3 Measure it

```bash
SEARCH_MODES=vector,keyword dotnet test tests/Lab.Retrieval.Tests --logger "console;verbosity=detailed"
```

On **Windows PowerShell** use: `$env:SEARCH_MODES="vector,keyword"; dotnet test tests/Lab.Retrieval.Tests --logger "console;verbosity=detailed"`

> **Checkpoint:** keyword wins on `exact_code`, loses on `paraphrase`. Abbreviations are poor for **both**. Hold that thought for the stretch in Part 6.

---

## Part 3: Hybrid search with Reciprocal Rank Fusion (6 minutes)

Keyword scores and vector scores are on different scales, so you cannot just add them. **RRF** ignores scores and uses only **rank**:

```
RRF score of a code = sum over the lists of 1 / (60 + rank in that list)
```

A code ranked high in **both** lists floats to the top. 60 is a common constant.

![RRF worked example: two ranked lists fused into one](docs/diagrams/lab-2-rrf-worked-example.svg)

### 3.1 Implement it

```text
Add mode=hybrid to SearchService. Run the vector search and the keyword search, each with limit 20.
Merge them with Reciprocal Rank Fusion using constant 60: for each code, score = sum of 1/(60+rank)
over the lists it appears in (rank starts at 1). Sort by score descending and return the top k
as [{code, description, score}]. Write the RRF merge as a small pure static method
(input: lists of codes in rank order; output: ordered codes with scores) so I can unit test it.
Then add xUnit tests in tests/Lab.Retrieval.Tests for the merge method:
(a) a code in both lists beats a code that is first in only one list,
(b) ties keep a stable order, (c) empty lists return empty.
```

### 3.2 Run all three

```bash
SEARCH_MODES=vector,keyword,hybrid dotnet test tests/Lab.Retrieval.Tests --logger "console;verbosity=detailed"
```

PowerShell: `$env:SEARCH_MODES="vector,keyword,hybrid"; dotnet test tests/Lab.Retrieval.Tests --logger "console;verbosity=detailed"`

> **Checkpoint:** hybrid should be **close to the best of both** in every category. Is it? If a category got worse, note it. That is a normal and useful finding.

---

## Part 4: Azure AI Search with a re-ranker (15 minutes)

Azure AI Search is a managed search service. It has keyword search (BM25), vector search, hybrid search and a **semantic ranker** that reorders the top results using a language model. You will use the **team index**, named `<IndexPrefix>-icd10` (for example `team07-icd10`).

> You do **not** create the Search service. It is already running. Your code creates and fills **an index inside it**.

### 4.1 Build the indexing tool

```text
Create a .NET 8 console project tools/SearchIndexer and add it to Lab.sln.
Packages: Azure.Identity, Azure.AI.OpenAI, Azure.Search.Documents, Microsoft.Extensions.Configuration.Json.
Read appsettings.Local.json (same pattern as tools/Ingest). Authenticate only with DefaultAzureCredential.
Index name = Search:IndexPrefix + "-icd10".
1. Create or update the index with fields:
   code (string, key, filterable, sortable), description (string, searchable, analyzer en.microsoft),
   embedding (Collection(Edm.Single), searchable, 1536 dimensions, vector search profile "hnsw-cosine").
   Vector search config: HNSW algorithm with cosine metric and a profile named "hnsw-cosine".
   Semantic configuration named "default": title field = code, content field = description.
2. Read data/icd10_sample.csv, embed "<code>: <description>" with the embeddings deployment in batches
   of 16 (retry on HTTP 429, up to 5 times), and upload with MergeOrUpload. Print the document count at the end.
3. It must be safe to run many times and to run at the same time as a teammate.
Never print tokens or settings.
```

Approve and run:

```bash
dotnet run --project tools/SearchIndexer
```

Expected: a line like `61 documents in index team07-icd10`. If the count is lower, wait 10 seconds and run again (the Search service counts a little late).

> **What you just did:** you created a search index **inside the shared Search service** using only your Entra identity and the roles the instructor gave your group. No keys.

### 4.2 Add the three Azure modes

```text
Add three modes to SearchService using Azure.Search.Documents and SearchClient for the index
(Search:IndexPrefix + "-icd10"). Create the SearchClient once as a singleton with DefaultAzureCredential.
- azure-vector: a VectorizedQuery from the embedding of q (k nearest = 20) and no search text.
- azure-hybrid: SearchText = q plus the same VectorizedQuery. Azure merges keyword and vector with RRF.
- azure-semantic: same as azure-hybrid, plus QueryType = Semantic and SemanticConfigurationName = "default".
  Use the semantic reranker score (RerankerScore) as the score for this mode.
Return the top k as [{code, description, score}]. Select only code and description.
If Azure returns an error, return 502 with a short message and log only the status code.
```

Rebuild and restart the API.

### 4.3 Try each mode

```bash
curl "http://localhost:5080/api/search?q=HTN&k=3&mode=azure-hybrid"
curl "http://localhost:5080/api/search?q=enlarged%20prostate%20with%20urinary%20symptoms&k=3&mode=azure-semantic"
```

### 4.4 Measure everything

```bash
SEARCH_MODES=vector,keyword,hybrid,azure-vector,azure-hybrid,azure-semantic dotnet test tests/Lab.Retrieval.Tests --logger "console;verbosity=detailed"
```

PowerShell: set `$env:SEARCH_MODES="vector,keyword,hybrid,azure-vector,azure-hybrid,azure-semantic"` first.

> **Checkpoint:** `out/retrieval-report.md` has rows for six modes. Fill in the table in Part 5.

---

## Part 5: Read the results like an engineer (6 minutes)

Copy your **overall hit@3** and your **per-category hit@3** into this table:

| Mode | Overall hit@3 | paraphrase | exact_code | abbreviation | specific | Avg ms |
|---|---|---|---|---|---|---|
| vector (pgvector) | | | | | | |
| keyword (Postgres) | | | | | | |
| hybrid (Postgres RRF) | | | | | | |
| azure-vector | | | | | | |
| azure-hybrid | | | | | | |
| azure-semantic | | | | | | |

Discuss with your teammates, then answer in your own words:

1. Which mode wins for **exact codes**? For **abbreviations**? For **paraphrases**?
2. Which mode is **slowest**? Is the gain worth the wait for a clinician typing in a form?
3. If your product had **millions** of documents and many users, what would pgvector make easy, and what would Azure AI Search make easy? (Think: operations, scaling, filters, semantic ranker, cost.)
4. Pick **one** mode for the coding assistant in Lab 3 and write why in one sentence.

Ask Claude Code to check your reasoning:

```text
Here is my comparison table: <paste it>. Tell me where my reading looks wrong or too strong.
Remember there are only 61 codes and 42 queries, so small differences may be noise.
Do not change any code.
```

> **Important habit:** with only 42 queries, a difference of one or two queries is **not** proof. Real evaluation needs hundreds of queries from real (de-identified) usage. You will build the habit and the gate in Day 4.

---

## Part 6 (stretch): Say "I don't know" with a score threshold (5 minutes)

Vector search always returns something, even for `zzzzqqq`. You saw this in Lab 1. A clinician could be misled by a confident-looking wrong code.

```text
Add an optional query parameter minScore to /api/search. Results with score below minScore are removed.
Then add a test that, for the modes vector and azure-semantic, calls every query in data/nonsense_queries.json
and every query in data/retrieval_queries.json, and prints for each mode: the highest top-1 score seen on
nonsense queries, and the lowest top-1 score seen on the real queries that were answered correctly.
From that, print a suggested threshold halfway between them, or say "no clean threshold" if they overlap.
```

Think: RRF scores (hybrid) are tiny and not comparable between queries. Which modes give a score you can safely use as a threshold?

## Part 7 (stretch): Mode picker in React, or a regression gate (QA)

### Developer track

```text
In web/src add a mode dropdown to SearchBox with the six modes and show the mode used and the time in ms
above the results table. Plain React with hooks, no new libraries. Show a friendly message when the API returns 501 or 502.
```

### QA track: your first quality gate

```text
Save the current overall hit@3 per mode to tests/Lab.Retrieval.Tests/baseline.json (commit this file).
Add a test that fails if hit@3 for hybrid or azure-semantic drops by more than 0.03 compared with the baseline.
Explain in a comment why a gate with a small allowed drop is better than "must be 1.0".
```

### Bonus: abbreviation expansion (and why it can mislead you)

Open `data/abbreviations.json`. Ask Claude Code to expand abbreviations in the query **before** searching (for example `HTN` becomes `HTN hypertension high blood pressure`), as a new query parameter `expand=true`. Re-measure.

The `abbreviation` score will jump. **Be honest about it:** the list was written knowing the test queries, so the score is inflated. In real life you build the list from a clinical source and test on **different** queries. This trap is called **overfitting to the test set**, and you will meet it again in Day 4.

---

## What you learned

- **Keyword** search wins on exact tokens. **Vector** search wins on meaning. **Hybrid** gets most of both.
- **RRF** merges ranked lists using ranks only, so different score scales do not matter.
- A **semantic ranker** reorders the top results and often helps near-neighbour cases, at the cost of time.
- Always **measure per category**. An overall number hides where the system fails.
- A **threshold** lets the system abstain. Not every score can be used as one.

## Final checklist

- [ ] `tests/Lab.Retrieval.Tests` prints a per-category report for all six modes and writes `out/retrieval-report.md`.
- [ ] `mode=keyword` and `mode=hybrid` work against **my** schema in PostgreSQL.
- [ ] The team index `<IndexPrefix>-icd10` has **61 documents**.
- [ ] My comparison table is filled in and I chose one mode with a reason.
- [ ] No keys, tokens or passwords in any file; `git status` does not list `appsettings.Local.json`.

## Next

**Lab 3:** the coding assistant. A visit note goes in; **candidate codes are retrieved** with the mode you picked, and a model (through **Semantic Kernel**) returns **structured JSON** suggestions with evidence quotes and missing-documentation flags.

---

## Troubleshooting

| Symptom | Likely cause | What to do |
|---|---|---|
| `501 mode not implemented yet` | You have not added that mode yet | Expected until you finish its part |
| `column "description_tsv" does not exist` | The startup SQL did not run | Restart the API; check the console for an SQL error |
| `must be owner of table icd10_codes` when adding the column | The table was created by another login | Make sure `Postgres:User` is **your** email; if it still fails, tell the instructor |
| Keyword search returns nothing for `E11.9` | The default text parser splits the code oddly | Make sure the query also checks `code = upper(@q)`; ask Claude Code to add it |
| `403 Forbidden` from Search when creating the index | Your sign-in has no Search role yet, or the token is old | Run `az login` again; if it persists, tell the instructor |
| `The semantic search feature is not enabled` (or similar 400) | The semantic ranker is not turned on for the service | Tell the instructor. Skip `azure-semantic` and continue |
| `404 Index not found` | Indexing has not run, or the prefix is wrong | Run `dotnet run --project tools/SearchIndexer`; compare `Search:IndexPrefix` with your values sheet |
| Document count is lower than 61 | Counts are eventually consistent | Wait 10 seconds and run the indexer again |
| HTTP **429** while embedding | Your team is using its token limit | Wait 30 seconds and run again |
| All `azure-*` modes much slower than Postgres | They make a network call and (for vector) an embedding call | Normal. Compare the Avg ms column |
| Report shows 0 for every mode | The API was not running, or the base URL is wrong | Start the API in Terminal 1; check `SEARCH_BASE_URL` |
