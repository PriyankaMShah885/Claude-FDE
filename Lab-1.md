# Lab 1: Embeddings, pgvector and a `/search` API

| | |
|---|---|
| **Day / Duration** | Day 1 · 45 minutes |
| **Format** | Guided, hands-on. Each person works in their own database schema. |
| **You will use** | VS Code, Claude Code, C# (.NET 8), React, Azure AI Foundry (embeddings model), PostgreSQL with pgvector |
| **You will produce** | (1) a tool that turns ICD-10-CM codes into vectors and stores them, (2) a `/api/search` endpoint that finds codes by meaning, (3) a measured score on 20 golden queries |
| **Builds on** | Lab 0 (your settings file works and the smoke test passes) |

---

## 1. What you are building

Today a clinician (or a coding agent) types **"burning when urinating"** and needs the code **N39.0, Urinary tract infection**. A normal keyword search fails because the words do not match. **Semantic search** compares **meaning**:

```
text ──► embeddings model ──► vector (1536 numbers) ──► stored in PostgreSQL (pgvector)
query ─► embeddings model ──► vector ──► "which stored vectors are closest?" ──► top matches
```

You will build the whole path, then **measure** how good it is. That measuring habit is the base for Day 4.

> **Reminder:** everything here uses **synthetic or public data only**. No real patient data, ever.

### Architecture at a glance

![Lab 1 architecture: ingest once, search on every request, measure with golden queries](docs/diagrams/lab-1-architecture.svg)

Path **A** runs once. Path **B** runs on every search. Path **C** measures the result. All three use the same embeddings model and your own database schema.

## 2. Learning objectives

By the end you can:

- Explain what an embedding is and what "closeness" means.
- Create a vector column and an HNSW index in PostgreSQL.
- Write the SQL for nearest-neighbour search using cosine distance (`<=>`).
- Expose it as a C# API endpoint and call it from React.
- Measure retrieval quality with a golden set (hit rate at 1 and at 3).

## 3. Before you start (2 minutes)

- [ ] Lab 0 smoke test passes: `dotnet run --project tools/CheckEnv` shows 4 × PASS.
- [ ] `az account show` shows your lab email (run `az login` again if not).
- [ ] You know your **schema name** (for example `u07`) and your **embeddings deployment name** (`embeddings`).
- [ ] `src/Lab.Api/appsettings.Local.json` exists. If not, copy `appsettings.Local.example.json` next to it and fill it in exactly like Lab 0 (the same values).
- [ ] Claude Code is open in the project folder. Run `/clear` so you start fresh. Claude Code will read your `CLAUDE.md` again.

> **Important rules for this lab**
> - Use **your own schema**. Your database login already points to it, so you do not need to type the schema name in SQL.
> - Keep database connection pools **small** (maximum 5). Forty-five people share one small database.
> - Never print tokens. Never paste keys.

---

## Part 1: Look at the data (3 minutes)

1. In the Explorer panel open `data/icd10_sample.csv`. It has **61 codes** with a code and a description.
2. Open `data/golden_queries.json`. It has **20 phrases** a person might type, each with the code that should come back.
3. Ask Claude Code (read-only):

```text
Look at data/icd10_sample.csv and data/golden_queries.json without changing anything.
Tell me: how many codes, how many golden queries, and give me 3 golden queries where
the words in the query are very different from the words in the code description.
```

> **Checkpoint:** you can name at least one query where keyword search would fail (for example "fainting spell" vs "Syncope and collapse").

## Part 2: Feel what an embedding is (7 minutes)

Before building, see the idea with your own eyes.

### 2.1 Ask Claude Code for a tiny demo

```text
Create a small .NET 8 console project in tools/EmbedDemo and add it to Lab.sln.
Packages: Azure.Identity, Azure.AI.OpenAI, Microsoft.Extensions.Configuration.Json.
Read settings from appsettings.Local.json (copy it into the output folder; the file is
git-ignored). Use DefaultAzureCredential. Use the embeddings deployment from settings.
Embed these 5 phrases in ONE request: "high blood pressure", "hypertension",
"low blood pressure", "broken leg", "fractured femur".
Print the vector length, then a table of cosine similarity between every pair, rounded to 2 decimals.
Do not print tokens.
```

1. Read Claude Code's plan, then **Allow** the file creation and the `dotnet add package` / `dotnet build` commands.
2. If `appsettings.Local.json` is in a different folder, copy yours into `tools/EmbedDemo/`.

### 2.2 Run it

```bash
dotnet run --project tools/EmbedDemo
```

You should see a **vector length of 1536** and a table. Look at it:

| Pair | What you expect |
|---|---|
| "high blood pressure" vs "hypertension" | **high** (close to 0.8 or more): same meaning, different words |
| "broken leg" vs "fractured femur" | **high** |
| "high blood pressure" vs "broken leg" | **low** |
| "high blood pressure" vs "low blood pressure" | **fairly high**: related topic, opposite meaning |

> **Think about it:** the last row is a warning. Embeddings measure *topical closeness*, not truth. "High" and "low" blood pressure sit close together. That is why we measure results and why humans review clinical output.

**Write down** one sentence in your own words: *an embedding is…*

> **Checkpoint:** you saw 1536 numbers per phrase, and similar meanings scored higher than unrelated ones.

---

## Part 3: Store codes as vectors in PostgreSQL (12 minutes)

### 3.1 Ask Claude Code to build the ingestion tool

```text
Create a .NET 8 console project in tools/Ingest and add it to Lab.sln.
Packages: Azure.Identity, Azure.AI.OpenAI, Npgsql, Pgvector, Microsoft.Extensions.Configuration.Json.
Requirements:
- Read settings from appsettings.Local.json (copied to the output folder, git-ignored).
- Authenticate with DefaultAzureCredential only. No keys or passwords.
- Connect to Postgres with Npgsql as the signed-in user: use an Entra access token for scope
  https://ossrdbms-aad.database.windows.net/.default as the password. Use
  NpgsqlDataSourceBuilder with UsePeriodicPasswordProvider so the token refreshes.
  Set SslMode=Require and Maximum Pool Size=5. Call UseVector() for pgvector.
- Create (if not exists) a table icd10_codes (code text primary key, description text not null,
  embedding vector(1536)). Do not specify a schema: my login's default schema is used.
- Read data/icd10_sample.csv (header: code,description).
- Embed the text "<code>: <description>" for each row, in batches of 16, using the embeddings
  deployment. If you get HTTP 429, wait and retry up to 5 times.
- Upsert each row (INSERT ... ON CONFLICT (code) DO UPDATE).
- Then create an HNSW index on embedding with vector_cosine_ops if it does not exist.
- Print progress and a final count of rows. Never print tokens or full settings.
```

1. Review the plan. Approve file creation and builds.
2. Open `tools/Ingest/Program.cs`. Find these four things and say them aloud to your partner:
   - Where the **token** replaces a password.
   - Where the **text to embed** is built.
   - Where the **vector** is saved.
   - Where the **index** is created.

### 3.2 Run it

```bash
dotnet run --project tools/Ingest
```

Expected: progress lines, then something like `61 rows in icd10_codes`.

### 3.3 Look at your data with SQL

Ask Claude Code:

```text
Give me the exact psql command (using an Entra token from
az account get-access-token --resource-type oss-rdbms as the password) to run
SELECT count(*) FROM icd10_codes; and SELECT code, description FROM icd10_codes LIMIT 3;
against my Postgres server from my settings file. Explain each part in one line. Do not run it.
```

Run the command Claude Code gives you in the VS Code terminal. If `psql` is not installed on your laptop, skip this step; the next part proves the data is there.

> **Checkpoint:** the ingestion tool printed **61 rows**. If it says fewer, or shows an error, use the troubleshooting table at the end.

> **What just happened:** each code was turned into a vector and saved **in your own schema**. The HNSW index makes nearest-neighbour search fast on large tables. With 61 rows you could scan them all, but production tables have millions.

---

## Part 4: Build the `/api/search` endpoint (10 minutes)

### 4.1 Ask Claude Code to add the endpoint

```text
In src/Lab.Api add a GET endpoint /api/search?q=<text>&k=<number> (default k=5, allowed 1 to 20).
Requirements:
- Embed q with the embeddings deployment, then query Postgres:
  SELECT code, description, 1 - (embedding <=> @q) AS score FROM icd10_codes
  ORDER BY embedding <=> @q LIMIT @k
  using a parameterised query (never string concatenation).
- Register the Azure OpenAI client and an NpgsqlDataSource once as singletons in DI, using
  DefaultAzureCredential, an Entra token password provider, SslMode=Require, Maximum Pool Size=5, UseVector().
- Read settings from configuration (appsettings.Local.json is already loaded).
- Return 400 if q is empty or longer than 300 characters. Return JSON: [{code, description, score}].
- Do not log the query text; log only its length and how many results were returned.
- Do not add any other language or framework.
```

2. Approve the edits. Then build:

```bash
dotnet build
```

It should end with `Build succeeded`.

What happens on one request:

![Lab 1 search request sequence: validate, get token, embed the query, query pgvector, return JSON](docs/diagrams/lab-1-search-sequence.svg)

### 4.2 Run and call it

In **one terminal**:

```bash
dotnet run --project src/Lab.Api
```

In a **second terminal** (click the **+** in the terminal panel):

```bash
curl "http://localhost:5080/api/search?q=burning%20when%20urinating&k=3"
```

**Expected:** a JSON list whose first item is **N39.0** (Urinary tract infection site not specified), with a score near the top of the list.

Try three more of your own, for example:

```bash
curl "http://localhost:5080/api/search?q=fainting%20spell&k=3"
curl "http://localhost:5080/api/search?q=sugar%20disease&k=3"
curl "http://localhost:5080/api/search?q=hurts%20when%20I%20breathe&k=3"
```

> **Checkpoint:** the first curl returns N39.0 first. Note which of your own queries worked and which did not. You will use this in a minute.

> **If you are on Windows PowerShell:** `curl` may be an alias with different behaviour. Use `curl.exe "http://localhost:5080/api/search?q=...&k=3"` instead.

---

## Part 5: Measure it (8 minutes)

"It looks good" is not evidence. Use the 20 golden queries.

### 5.1 Ask Claude Code for an evaluation test

```text
Create an xUnit test project tests/Lab.Search.Tests (net8.0) and add it to Lab.sln.
Read data/golden_queries.json (path relative to the repo root, found by walking up from the
test's base directory). For each query, call GET http://localhost:5080/api/search?q=...&k=3.
Compute hit@1 (expected code is first) and hit@3 (expected code is in the first three).
Print both rates and list every query that missed at k=3 with what was returned.
Make the test fail if hit@3 is below 0.80. Put the base URL in an environment variable
SEARCH_BASE_URL with default http://localhost:5080. Do not print secrets.
```

### 5.2 Run it (the API from Part 4 must still be running)

```bash
dotnet test
```

You will see **hit@1**, **hit@3** and the list of misses.

| Your result | What it means |
|---|---|
| hit@3 ≥ 0.80 | Good for a first version. |
| hit@3 < 0.80 | The test fails on purpose. Look at the misses. |

### 5.3 Think like an engineer

Look at any misses. Ask Claude Code:

```text
Here are the queries that missed and what was returned: <paste the miss list>.
For each, suggest in one sentence why embeddings may have ranked it lower, and one
change we could try (for example improving the text we embed, or adding a keyword search).
Do not change any code yet.
```

Write down **one** idea. Tomorrow's lab (Lab 2) tries exactly these ideas.

> **Checkpoint:** you know your **hit@1** and **hit@3** numbers. Write them here: hit@1 = ____ hit@3 = ____

---

## Part 6: Show it in React (stretch, or QA track)

### Developer track: search box

```text
In web/src add a SearchBox component used by App.jsx. A text input and a Search button call
/api/search?q=...&k=5 and show results as a table (code, description, score to 2 decimals).
Show "No results" and an error message when the call fails. Plain React with hooks, no new libraries.
```

Run both servers: `dotnet run --project src/Lab.Api` and, in another terminal, `cd web`, `npm install`, `npm run dev`. Open the address Vite prints and search "chest hurts".

### QA track: test the edges

```text
Extend tests/Lab.Search.Tests with edge-case tests for /api/search: empty q (expect 400),
q longer than 300 characters (expect 400), k=0 and k=100 (expect 400), a q with quotes and
SQL characters like  ' ; --  (expect 200 and no error), and a nonsense query like "zzzzqqq"
(expect 200 with results; note the top score). Explain in a comment why a nonsense query still
returns results with vector search.
```

> **Think about it (QA):** a vector search **always returns something**, even for nonsense. What would you do in a product so a user is not misled? (Day 2 covers thresholds and abstaining.)

---

## What you learned

- An **embedding** turns text into numbers so that similar meanings are close together.
- **pgvector** stores vectors in PostgreSQL; `<=>` is cosine distance; an **HNSW** index makes search fast.
- A **parameterised SQL query** keeps the endpoint safe from injection.
- **Measure** with a golden set: hit@1, hit@3.
- Embeddings find *topical* closeness, not truth. Humans and tests stay in the loop.

## Final checklist

- [ ] The embedding demo printed 1536-length vectors and a similarity table.
- [ ] `tools/Ingest` loaded 61 rows into `icd10_codes` in **my** schema.
- [ ] `/api/search?q=burning when urinating` returns N39.0 first.
- [ ] `dotnet test` printed my hit@1 and hit@3.
- [ ] No keys, tokens or passwords are in any file (`git status` shows `appsettings.Local.json` is not tracked).
- [ ] I wrote down one idea to improve the misses.

## Next

**Lab 2 (Day 2):** improve retrieval with hybrid search, the semantic ranker and re-ranking in Azure AI Search, and compare each mode on the same golden queries.

---

## Troubleshooting

| Symptom | Likely cause | What to do |
|---|---|---|
| `password authentication failed for user ...` | Token expired or not requested, or `Postgres:User` is not your sign-in email | Run `az login` again; check `Postgres:User` in the settings file |
| `type "vector" does not exist` | Search path or extension issue | Ask Claude Code to call `UseVector()` on the data source builder; if it persists, tell the instructor |
| `permission denied for schema` | You connected as the wrong user | Check `Postgres:User`; run `az account show` |
| `relation "icd10_codes" does not exist` | Ingestion has not run, or it ran as a different user | Run `dotnet run --project tools/Ingest` again |
| `expected 1536 dimensions, not 3072` | The embeddings deployment is not the expected model | Tell the instructor; do not change dimensions yourself |
| HTTP **429** from the embeddings call | Your team is hitting its token-per-minute limit | Wait 30 seconds and retry; make sure batches are 16 or smaller |
| `too many connections` | Connection pool too large or many programs open | Stop extra running programs; keep **Maximum Pool Size=5** |
| `404 DeploymentNotFound` | Wrong deployment name | Use the name from your lab values (`embeddings`) |
| Build error `package not found` | Packages not restored | `dotnet restore` |
| `curl` shows nothing or "connection refused" | The API is not running | Start it in the first terminal and wait for "Now listening" |
| `dotnet test` cannot reach the API | API not running, or wrong port | Keep the API terminal running; port is `5080` |

---

## Appendix: Handy SQL (for the curious)

```sql
-- how many vectors do I have?
SELECT count(*) FROM icd10_codes;

-- nearest 3 to an existing code's own vector (should return itself first)
SELECT b.code, b.description, 1 - (b.embedding <=> a.embedding) AS score
FROM icd10_codes a, icd10_codes b
WHERE a.code = 'N39.0'
ORDER BY b.embedding <=> a.embedding
LIMIT 3;
```
