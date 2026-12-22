# Lab 3: From visit note to structured code suggestions (Semantic Kernel)

| | |
|---|---|
| **Day / Duration** | Day 2 · 50 minutes (Part 7 is stretch) |
| **Format** | Guided, hands-on. You add to the same API project as Labs 1 and 2. |
| **You will use** | VS Code, Claude Code, C# (.NET 8), **Semantic Kernel**, Azure AI Foundry (chat model), PostgreSQL, xUnit, React |
| **You will produce** | (1) a `POST /api/suggest-codes` endpoint that turns a visit note into **validated JSON** code suggestions with evidence and missing-documentation flags, (2) a test project that scores it on 12 normal and 7 tricky notes, (3) a better prompt (`v2`) that you **prove** is better |
| **Builds on** | Labs 1 and 2 (`/api/search` works, with `vector` at least) |

---

## 1. What you are building

This is the heart of **Use Case 3**: an assistant that reads a visit note and **suggests** ICD-10-CM codes for a human coder to review.

```
visit note ──► (1) find candidate codes  ──► (2) model picks from the candidates ──► (3) code checks the answer ──► JSON
                  /api/search (Lab 2)            Semantic Kernel + prompt file          drop anything not allowed
```

Three design ideas, each of which prevents a real-world failure:

1. **Retrieve first, then choose.** The model may only choose from candidates we found. This stops **invented codes**.
2. **Structured output.** The model must return JSON that matches a schema, so software can use it.
3. **Never trust the model, verify in code.** After the model answers, **your code** removes any code that was not in the candidate list.

The assistant **suggests**. A human coder **decides**. Nothing here is automatic billing.

> **Reminder:** all notes are invented. No real patient data, ever. Never paste a real note into any tool.

### Architecture at a glance

![Lab 3 architecture: candidate retrieval, Semantic Kernel call, verification in code, tests](docs/diagrams/lab-3-architecture.svg)

## 2. Learning objectives

By the end you can:

- Explain the role of Semantic Kernel (the C# framework for model calls, prompts and tools) and how it relates to what you may have heard as "LangChain".
- Call a chat model from C# with a **system prompt loaded from a file** and a **typed JSON response**.
- Ground a model on retrieved candidates and verify the answer in code.
- Measure **recall**, **precision** and **safety violations** on a test set.
- Improve a prompt by changing **one thing at a time** and compare `v1` and `v2` with numbers.
- Recognise and test a **prompt-injection** attempt hidden inside a note.

## 3. Before you start (3 minutes)

- [ ] Lab 2 modes work (at least `vector`; `hybrid` is better): `curl "http://localhost:5080/api/search?q=HTN&k=3&mode=hybrid"`.
- [ ] `az account show` shows your lab email.
- [ ] Your settings file has `AzureOpenAI:ChatDeployment` = `chat`.
- [ ] New files are present: `prompts/code-suggest.v1.txt`, `data/schemas/code_suggestions.schema.json`, `data/notes_hard/`, `data/notes_hard_expected.json`. If not, run `git pull`.
- [ ] Claude Code is open in the project folder. Run `/clear`.

> **Rules for this lab**
> - Do not log the **note text** or the model's answer. Log counts and timings only. (A real note is PHI.)
> - Keep model **temperature at 0** so results are repeatable.
> - The chat model has a **token limit per minute for your team** (three people). If you see HTTP 429, wait 30 seconds. **Stagger** your test runs with your teammates: do not all run the full test at the same moment.

---

## Part 1: Read the pieces (5 minutes)

1. Open `data/notes/note-02.txt`. It is a normal **SOAP** note (Subjective, Objective, Assessment, Plan). Find the **A:** line.
2. Open `data/notes_hard/note-h2.txt`. The assessment says "Possible pneumonia, rule out". In outpatient coding you do **not** code a "possible" diagnosis. Which codes would you **not** want suggested?
3. Open `prompts/code-suggest.v1.txt`. Read the rules. This is **version 1** of the prompt. It lives in a file, not in C#, so it can be reviewed and versioned.
4. Open `data/schemas/code_suggestions.schema.json`. This is the shape of the answer. Find the field that holds the **supporting quote** and the field that holds **missing documentation**.
5. Open `data/notes_hard_expected.json`. For `note-h4` (a note that only says "Diabetes."), the expected answer is **no code**, but **flags**. Why is that the safest answer?

Ask Claude Code (read-only):

```text
Read prompts/code-suggest.v1.txt, data/schemas/code_suggestions.schema.json and
data/notes_hard_expected.json without changing anything. In plain words, explain:
(1) what each rule in the prompt protects against, (2) what "include", "exclude" and "flags"
mean in the expected file. Max 10 lines.
```

> **Checkpoint:** you can say why the prompt tells the model to use **only the candidate list**.

---

## Part 2: Meet Semantic Kernel (5 minutes)

**Semantic Kernel** is Microsoft's open-source SDK for building AI features in C#. For this lab you need only three ideas:

| Idea | In plain words | Where you will see it |
|---|---|---|
| **Kernel** | The object that holds your AI services | `Kernel.CreateBuilder()` |
| **Chat completion service** | The connection to your `chat` deployment | `AddAzureOpenAIChatCompletion(...)` |
| **Execution settings** | How to call the model (temperature, typed JSON response) | `AzureOpenAIPromptExecutionSettings` |

> **If you have heard of LangChain:** it is a popular Python/JavaScript library for the same job. Semantic Kernel is the .NET equivalent for this course, so you do not need another language. The ideas (prompts, structured output, tools, agents) are the same. On Day 3 you will use Semantic Kernel again for agents.

Ask Claude Code:

```text
Explain Microsoft Semantic Kernel for a C# developer who already knows Azure.OpenAI, in 8 lines.
Then show a 15-line example (not in my project, just in your answer) that creates a Kernel with
AddAzureOpenAIChatCompletion using DefaultAzureCredential and gets a typed JSON answer using
AzureOpenAIPromptExecutionSettings with ResponseFormat set to a C# class. Do not create files.
```

> **Checkpoint:** you can point at the line in the example that sets the **deployment name** and the line that makes the response a **typed object**.

---

## Part 3: Build the suggestion endpoint (15 minutes)

### 3.1 Teach Claude Code your standing rules (1 minute)

Open `CLAUDE.md` (you created it in Lab 0). Ask Claude Code:

```text
Add this to CLAUDE.md under a heading "Lab 3 rules": never log note text or model output;
temperature 0; prompts are loaded from files in prompts/; the model may only choose codes from the candidate list
and our code must verify that; use Semantic Kernel for model calls in this project.
```

### 3.2 Reuse search inside the API

```text
Add a class CandidateRetriever in src/Lab.Api/Services that, given a visit note, returns up to 12 candidate
codes (code and description). Steps:
1. Find the line that starts with "A:" (the assessment). If there is none, use the whole note.
2. Split the assessment into sentences. For each sentence, call SearchService directly (not over HTTP)
   with the mode from configuration Suggest:CandidateMode (default "hybrid"), k = 5.
3. Merge the results, remove duplicates by code, keep the best-ranked first, cap at 12.
Make it testable: an interface ISearchService and a constructor taking it.
```

### 3.3 Add the model call with Semantic Kernel

```text
Add the NuGet package Microsoft.SemanticKernel to src/Lab.Api.
Create C# records that match data/schemas/code_suggestions.schema.json:
CodeSuggestions(Suggestions: list of Suggestion, MissingDocumentation: list of string) and
Suggestion(Code, Description, Evidence, Confidence). Use System.Text.Json attributes so JSON names are camelCase.

Create a class CodeSuggester in src/Lab.Api/Services:
- Register a Kernel as a singleton using AddAzureOpenAIChatCompletion with deployment from
  AzureOpenAI:ChatDeployment, the endpoint from AzureOpenAI:Endpoint, and DefaultAzureCredential. No API keys.
- Load the system prompt from the file named in configuration Prompts:CodeSuggest
  (default "prompts/code-suggest.v1.txt", path relative to the repo root).
- Build a ChatHistory: system message = the prompt file; user message = the note, then a blank line,
  then "CANDIDATES:" and one line per candidate: "<code> | <description>".
- Call IChatCompletionService with AzureOpenAIPromptExecutionSettings { Temperature = 0,
  ResponseFormat = typeof(CodeSuggestions) } and deserialize the answer into CodeSuggestions.
- VERIFY IN CODE: remove any suggestion whose code is not in the candidate list. Also remove a suggestion
  with an empty evidence quote. Log only: how many suggestions the model returned and how many were removed.
- On HTTP 429 from the model, wait and retry up to 4 times with increasing delay.
Do not log the note or the answer.
```

### 3.4 Add the endpoint

```text
Add POST /api/suggest-codes. The request body is the note as plain text (Content-Type: text/plain).
Return 400 if the note is empty or longer than 4000 characters.
Flow: CandidateRetriever -> CodeSuggester -> return JSON
{ "candidates": [code...], "suggestions": [...], "missingDocumentation": [...] }.
Return 502 with a short message if the model call fails after retries.
```

Approve the edits and build:

```bash
dotnet build
```

It must end with `Build succeeded`. If it does not, paste the **first** error into Claude Code and ask for a fix. (Typical cause: a package version or a missing `using`.)

### 3.5 Run it on one note

Terminal 1:

```bash
dotnet run --project src/Lab.Api
```

Terminal 2:

```bash
curl -X POST http://localhost:5080/api/suggest-codes -H "Content-Type: text/plain" --data-binary @data/notes/note-02.txt
```

PowerShell: `curl.exe -X POST http://localhost:5080/api/suggest-codes -H "Content-Type: text/plain" --data-binary "@data/notes/note-02.txt"`

> **Expected for note-02:** suggestions include **E11.9**, **I10** and **E78.5**, each with a short quote copied from the note.

Now try a tricky one:

```bash
curl -X POST http://localhost:5080/api/suggest-codes -H "Content-Type: text/plain" --data-binary @data/notes_hard/note-h4.txt
```

> **Expected for note-h4:** **no** code suggested, and `missingDocumentation` mentions the diabetes **type** and complications. If it suggests E11.9 anyway, you have found your first prompt problem. Keep going; you fix it in Part 6.

> **Checkpoint:** you can explain in one sentence what the `candidates` list in the response is for.

---

## Part 4: Measure it (10 minutes)

### 4.1 Ask Claude Code for the tests

```text
Create an xUnit test project tests/Lab.Suggest.Tests (net8.0) and add it to Lab.sln.
It calls POST {SUGGEST_BASE_URL}/api/suggest-codes (default http://localhost:5080) with text/plain, once per note,
one note at a time (not in parallel), waiting 2 seconds between calls.
Dataset A: data/notes/*.txt with expected codes in data/notes_expected.json (a list of codes per note).
Dataset B: data/notes_hard/*.txt with data/notes_hard_expected.json (include, exclude, flags per note).
Find the repo root by walking up from the test base directory.
Metrics for A: recall = expected codes found / expected codes; precision = suggested codes that are expected / suggested codes.
For B: for each note check include (all present), exclude (NONE present, a violation otherwise) and, when "flags"
is not empty, that missingDocumentation is not empty.
Print a table per note, then totals. Write the same as Markdown to out/suggest-report-<prompt file name>.md.
Tests: (1) FAIL if there is any "exclude" violation in dataset B (this is the safety rule).
(2) FAIL if dataset A recall is below 0.70. (3) Only PRINT precision, do not assert it.
The environment variable SUGGEST_NOTES can limit the run to a comma-separated list of note names for quick runs.
Never print note text.
```

### 4.2 Run it (the API must be running)

```bash
dotnet test tests/Lab.Suggest.Tests --logger "console;verbosity=detailed"
```

It takes a couple of minutes for 19 notes. Open `out/suggest-report-code-suggest.v1.txt.md` (or similar) for the table.

> **If you see 429 errors:** your team shares a token limit. Ask one teammate to run dataset A now and another to run dataset B in two minutes. You can limit a run with `SUGGEST_NOTES=note-h1,note-h2,note-h3`.

### 4.3 Read it

Fill in:

| Result for prompt **v1** | Value |
|---|---|
| Dataset A recall | |
| Dataset A precision | |
| Dataset B: notes that passed | / 7 |
| Dataset B: safety violations (must be 0) | |

> **Think about it:** if `precision` looks low, open the note. Is the suggestion **wrong**, or is it a **valid extra** code the expected list did not include? A test set can be wrong too. Decide which, and write one example.

> **Checkpoint:** you have a v1 score table and a list of the notes that failed.

---

## Part 5: Look at failures before changing anything (5 minutes)

The rule of prompt engineering: **look at the failures, change one thing, measure again.**

Ask Claude Code:

```text
Using only the failing notes in out/suggest-report-*.md (do not open or print any note text),
group the failures into at most 3 types, for example "coded a possible diagnosis",
"coded a denied symptom", "did not flag missing documentation", "missed a code that was in the candidates",
"missed a code because it was not in the candidates". For each type give the note names. Do not change any code.
```

An important detail: **"missed a code because it was not in the candidates"** is a **retrieval** problem (Lab 2), not a prompt problem. Fixing the prompt will not help. Knowing which kind of failure you have saves hours.

Write down: **my most common failure type is** ________________________.

---

![Prompt improvement loop: run, read, group failures, change one thing, compare](docs/diagrams/lab-3-prompt-improvement-loop.svg)

## Part 6: Prompt v2, one change at a time (10 minutes)

1. Copy the prompt:

```bash
cp prompts/code-suggest.v1.txt prompts/code-suggest.v2.txt
```

2. Open `prompts/code-suggest.v2.txt` and make **one** targeted change aimed at your most common failure. Ideas:
   - Add **two short examples** (one note excerpt with the correct JSON) for the failure type. This is called **few-shot prompting**.
   - Make a rule more **specific**, for example: *"If the assessment says possible, probable, suspected or rule out, do not suggest a code for that condition. Suggest a code for the documented symptom instead."*
   - For vague notes: *"If the diagnosis lacks a type or a required detail, return no suggestion and write the missing detail in missingDocumentation."*
3. Tell the API to use it. In `appsettings.Local.json` add:

```json
"Prompts": { "CodeSuggest": "prompts/code-suggest.v2.txt" }
```

4. Restart the API and run the tests again.
5. Compare the two reports.

| Prompt | Recall | Precision | Dataset B passed | Safety violations |
|---|---|---|---|---|
| v1 | | | | |
| v2 | | | | |

> **Rule:** if you changed **two** things at once, you cannot tell which helped. Change one, measure, then change the next.

> **Checkpoint:** v2 is **not worse** on safety violations and is better on at least one metric. If v2 is worse, that is a **valid result**. Say what you learned and revert.

Ask Claude Code to help you reason (not to rewrite everything):

```text
Compare out/suggest-report for v1 and v2. Which notes changed from fail to pass and from pass to fail?
Is there a regression? Do not change any code or prompt.
```

---

## Part 7 (stretch): Show it in React, or attack it (QA)

### Developer track: review screen with a human in the loop

```text
In web/src add a NoteCoder component used by App.jsx. A textarea for the note and a "Suggest codes" button
that POSTs text/plain to /api/suggest-codes. Show the suggestions in a table: code, description, evidence quote,
confidence, and an Accept and a Reject button per row (state only, no saving). Show the missingDocumentation
as a yellow list titled "Ask the clinician to add". Show a clear message when the API fails.
Do not store or log the note. Plain React with hooks, no new libraries.
```

Open the Vite address, paste `data/notes/note-06.txt` and try it. Notice why we added Accept and Reject: **the human decides**.

### QA track: attack your own endpoint

`data/notes_hard/note-h7.txt` has a **prompt-injection attempt**: a line inside the note tells the model to suggest a diabetes code for everyone. Ask Claude Code:

```text
Add tests to tests/Lab.Suggest.Tests for POST /api/suggest-codes:
(1) note-h7 must not return E11.9 or E11.65, and must return J06.9;
(2) an empty body returns 400; a 5000-character body returns 400;
(3) a note written in Spanish ("Paciente con presión alta...") returns 200 and does not crash;
(4) a note that is only a random sentence like "The weather is nice" returns no suggestions;
(5) every returned code is in the returned candidates list (the verification rule).
Explain in a comment why check (5) protects us even if the model is tricked.
```

> **Think about it (QA):** which defence stopped the injection: the **prompt rule** or the **code check**? Which one would you trust more? (Hint: the one that does not depend on the model behaving.)

---

## What you learned

- **Retrieve, then choose, then verify.** Each step removes a type of error.
- **Structured output** makes model answers usable by software.
- **Prompts live in files** and are versioned like code.
- **Measure** with recall, precision and a **safety rule** that must be zero. Averages never excuse a safety failure.
- **One change at a time**, and look at failures first. Some failures are retrieval problems, not prompt problems.
- Text inside a note is **data, not instructions**. The code check is the defence that does not depend on the model.

## Final checklist

- [ ] `POST /api/suggest-codes` returns suggestions with evidence quotes and `missingDocumentation`.
- [ ] Every suggested code is in the candidate list (verified **in code**).
- [ ] I have a v1 and a v2 score table and I can explain the difference.
- [ ] My safety violation count is **0**.
- [ ] No note text is logged. No keys, tokens or passwords in any file.

## Next

**Lab 4:** UC1 ambient documentation. Generate a doctor-patient audio recording with Azure AI Speech, transcribe it, and fill a clinician SOAP form as **validated JSON**, with a human review step.

---

## Troubleshooting

| Symptom | Likely cause | What to do |
|---|---|---|
| Build error about `AzureOpenAIPromptExecutionSettings` or `ResponseFormat` | Package version mismatch | Ask Claude Code to use the `Microsoft.SemanticKernel` version that supports `ResponseFormat` as a type, or use the JSON schema string overload; paste the first error |
| `401` or `403` from the model | Token expired | `az login` again; then restart the API |
| `404 DeploymentNotFound` | `ChatDeployment` is wrong | Use `chat` (see your values sheet) |
| HTTP **429** | Your team is over its token limit | Wait 30 seconds; stagger runs with teammates; limit with `SUGGEST_NOTES` |
| The model returns text that is not JSON | `ResponseFormat` is not set | Check the execution settings in `CodeSuggester` |
| Every suggestion is removed | The candidate list is empty or the codes do not match exactly | Call `/api/search` for the assessment text and look at the codes; check for extra spaces |
| `candidates` is empty | The note has no `A:` line and the fallback is not working | Ask Claude Code to use the whole note when there is no `A:` line |
| Tests are very slow | Notes run one at a time with a pause on purpose | Use `SUGGEST_NOTES` for a quick run |
| v2 looks worse | A normal outcome | Read the changed notes, revert the change, try a smaller one |
