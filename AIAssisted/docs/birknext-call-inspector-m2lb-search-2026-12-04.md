# Call inspector: testing US 52582, US 52747 and bugs 52361, 52363, 52365 (M2LB)

2026-12-04 · System Settings → Target Environment → **Endpoint Discovery** → expand a call · verdicts in **API Quality Review → Seen in real use**

This guide explains how a manual tester uses BirkNext's call inspector to:

- check each acceptance criterion of **US 52582 «Søkekriterier og format ved søk på en del av BirkId og navn»**
- test the masking rules of **US 52747 «Maskering av søkeresultat ved søk på barn»**
- reproduce **bug 52361 «Søk på Birk-ID fungerer ikke»**
- reproduce **bug 52363 «TjenesteService feiler»**: a call blocked by the firewall (WAF) before it reached the API
- reproduce **bug 52365**: any role gives access to admin functionality

No developer tools are needed.

> **Ready-made testplan:** **Manual Testing → Testplaner → «M2LB – Iterasjon 14»** (badge **Fra BirkNext**) holds all of these scenarios as 15 test cases in Norwegian, with step-by-step actions and expected results. It is created automatically for M2LB projects. It is an ordinary testplan after that, so you can edit, copy, share, archive or delete it, and it is not created again. Testoversikt lists it under **Testplaner fra BirkNext**.

## Before you start

1. Start the **Local HTTPS proxy** for the M2LB QA (or dev) environment and open the app in the **proxy browser**. Sign in as usual.
2. In Endpoint Discovery, turn on **Show real values** for this environment. With it off you only see the *structure* of each call (field names and types). To see the search text you typed and which children came back, values must be on.
   - Secrets (Authorization, cookies, tokens, password fields) are always hidden.
   - Values are kept **in memory only** and disappear when the proxy stops. Turning the switch off wipes them at once.
   - The switch is remembered per environment in this browser. It applies from the moment it is turned on: calls captured earlier keep showing their structure only.
   - **Do not stop the proxy in the middle of a test.** Stopping it wipes every captured call. To switch user, sign out and sign in again in the proxy browser. The proxy picks up the new sign-in, and every call shows which sign-in made it (**Signed in as**).
3. Read the seed data note in the US: in dev and QA the seed BirkIds are **B999-9001 … B999-9007**, so they are found with `999-`. The databases must have been reset after deploy.

## What the inspector gives you

| Tool | Use it for |
|---|---|
| **Call list** (per endpoint, newest first) | The last 10 calls of the search endpoint, with status, time, size and **Signed in as** (a short one-way reference to the user, never a name or token) |
| **Roles in the sign-in** | The role and scope *names* the sign-in carried for that call (for example `Saksbehandler`, `access_as_user`) and how many groups it had. Group ids, names and the token itself are never shown |
| **Who answered** | Shown when the answer did not come from the API: **Blocked before it reached the API** (firewall/WAF), **Gateway could not reach the API** (502/503/504), or **Not the API's answer** (a web page instead of data). Lists the evidence and the **reference** (`x-azure-ref`, `cf-ray`, …) the platform team looks up in the firewall log |
| **Request** group | What the app actually sent: URL and query, GraphQL operation and variables, headers |
| **Response** group | What came back: status, the list of children (or its structure), GraphQL data/errors |
| **Timing & size** | Server wait, download time, wire and unpacked size |
| **Data protection** | Which fields the app sent in clear text, masked, hashed or as an opaque id |
| **Start watching** (live timeline) | Proves whether an action in the app made a call at all |
| **Resend with changes** | Sends an edited copy of a read-only call (REST GET or GraphQL query) with your own signed-in session |
| **Compare calls** | Picks two calls of the same endpoint (for example the same search by two users) and lists the differences field by field: present vs missing, clear text vs masked |
| **Download** | Request/response body, GraphQL query and variables, the whole call as `.har`, or **Copy as cURL** for a bug report |

> **Copy as cURL** contains `Authorization: Bearer •••` (masked). To run it yourself, paste your own token in place of the dots. Use **Resend with changes** instead when you only want to try a variation.

## How to test

### A. Test session for US 52582 (about 20 minutes)

1. **Prepare.**
   - Start the proxy for M2LB QA and sign in through the proxy browser as a case worker *with* normal access.
   - Turn on **Show real values**.
   - Have these at hand: the seed BirkIds (B999-9001 … B999-9007, or the B025/B026 children from the AC text), one test child's full name, and one Kode 6/7 test child's BirkId and name.
2. **Find the search endpoint.**
   - In the app, search for any known BirkId.
   - In **Endpoint Discovery → Pages**, expand the newest REST or GraphQL row for the search. It is usually a `GET …/search?…` call or a GraphQL query named like `SokBarn`.
   - Open its newest call. This is the call you resend in later steps.
3. **AC 1–3 (what is sent, what is found).**
   - For each search text in the AC table, either search in the app or use **Resend with changes** and edit only the search text.
   - Each time, check **Request** (text and parameter or operation) and **Response** (which children, how many).
   - Download the `.har` of one passing call per AC.
4. **AC 4–5 (nothing is sent for short text).**
   - Click **Start watching**, then type `2` and search, then `2-` and search. The timeline must stay at **No calls since …**.
   - On screen: «Skriv minst 2 tegn» is shown and «Ingen treff» is not.
   - Type `25-` and search: exactly one call appears, and its text keeps the hyphen.
5. **AC 6 (the API enforces the same minimum).**
   - On the search call from step 2, **Resend with changes** with `2`, then `2-`, then `25`.
   - Expect 400 (or a GraphQL error) stating the minimum 2, 400 again, then 200.
6. **AC 7 (hidden children stay hidden).**
   - Keep the proxy running. In the proxy browser, sign out and sign in as a user *without* access to Kode 6/7.
   - Search the Kode 6/7 child by BirkId and by name.
   - Check: the response has no such child, **Declared totals** shows no mismatch, and **Data protection** lists no hidden person's fields.
   - **Compare calls** with the same search made earlier by the user *with* access: the child, and its fields, must appear only in the first call.
7. **Record.**
   - Mark each AC passed or failed in the Manual Testing run and attach the downloaded `.har` files.
   - Open **API Quality Review → Seen in real use** *before* you stop the proxy. It judges the calls of the running session, and they are gone after a stop. Download the report if you want to keep the verdicts.
   - Turn **Show real values** off when you are done (or stop the proxy). Captured values are wiped either way.

### B. Testing the call inspector itself (BirkNext QA)

| # | Step | Expected |
|---|---|---|
| 1 | With **Show real values** off, open any JSON call | Body shows field names with ‹text›, ‹number›, ‹date›…; arrays show `// N items, first shown`; query values show ‹hidden› |
| 2 | Look at the request headers of an authenticated call | `Authorization: Bearer •••••• secret`; `Cookie` shows names only |
| 3 | Turn **Show real values** on and repeat the action | The new call shows real values; fields like `password`/`token` still show `•••••• secret` |
| 4 | Turn **Show real values** off | Every captured call falls back to structure immediately (values wiped), without a page reload |
| 5 | Open a gzip/br-compressed call | **Size** shows both wire and unpacked size, plus the compression type |
| 6 | Open a large response (> 512 KB) | Note "Only the first 512 KB are kept…"; size is still the full size |
| 7 | **Resend with changes** on a GET or GraphQL query | New call labelled **Resent by you**, with status and body |
| 8 | Try **Resend** on a POST/PUT/DELETE or a GraphQL mutation | Refused with a plain explanation; nothing is sent |
| 9 | **Start watching**, do nothing for 10 s | **No calls since …** |
| 10 | **Download** each item (request, response, GraphQL query/variables, `.har`) and **Copy as cURL** | Files open in an editor / import into Postman; secrets masked |
| 11 | Stop the proxy | Calls are gone from the inspector; nothing about them is saved in the database |
| 12 | Browse the app normally with the inspector open | The app behaves exactly as without BirkNext (same responses, no visible delay) |
| 13 | Sign out and in as another user in the proxy browser, repeat a search | The new call shows a different **Signed in as** reference; older calls keep theirs |
| 14 | **Compare calls** on two calls of the same endpoint | Differences are grouped: missing fields, clear vs masked fields, items only in one call; identical fields are collapsed |
| 15 | Open a call whose JSON says `totalCount` larger than the list, without paging | **Declared totals** shows the mismatch (total vs returned items) |
| 16 | Open a call that returns personal fields masked by the app (e.g. `"fnr": "123456*****"`) | **Data protection** lists the field as **Masked by app**, not as personal data in clear text |
| 17 | Open a call made while signed in, then sign in as a user with other roles and repeat | **Roles in the sign-in** shows each call's own role/scope names and group count; no group ids, no token |
| 18 | Open a call the firewall blocked (403 web page from Front Door / Application Gateway) | **Who answered: Blocked before it reached the API**, who blocked it, the evidence and the reference; the block page itself is not shown |
| 19 | Open a 403 that the API itself returned (JSON / problem+json) | No **Who answered** panel: that is the API's own authorization answer, not a firewall block |
| 20 | Open an ordinary page (HTML, 200) | Nothing of the page is kept (only error pages are read, at most 4 KB, to tell who answered) |

## US 52582: acceptance criteria

| AC | Criterion (short) | How to test it in BirkNext | Pass when |
|---|---|---|---|
| 1 | B025-0123 is found by `25-`, `-012` and `b025-0123` (case does not matter) | Search each text in the app. Open the newest call of the search endpoint after each search. Optionally use **Resend with changes** on the first call and only change the search text (faster than typing in the app). | The **Request** shows the text you typed. The **Response** list contains B025-0123 each time. |
| 2 | With B025-0001, B025-0002 and B026-0001, `-0001` finds B025-0001 and B026-0001, not B025-0002 | Search `-0001` and open the call. | The **Response** shows `2 items`: B025-0001 and B026-0001, and B025-0002 is not there. |
| 3 | A UUID, text starting with BIRK, BirkId format or text with a digit is a BirkId search; other text is a name search (Anne-Marie is a name) | Search for each kind of text. In each call, compare **Request → query / GraphQL variables / operation**. | BirkId-type text sends the BirkId search parameter or operation. `Anne-Marie` sends the name search. |
| 4 | A BirkId search needs at least 2 letters or digits (the hyphen does not count but stays in the text); a name search needs at least 2 characters | Click **Start watching**, then type `2-` and search. Then type `25-` and search. | After `2-` the timeline says **No calls since …** (no request was sent). After `25-` a call appears, and its request contains `25-` *with* the hyphen. |
| 5 | Too short text shows «Skriv minst 2 tegn»; no request is sent and «Ingen treff» is not shown | **Start watching**, type one character and search. | **No calls since …** (network evidence). *On screen*, check that «Skriv minst 2 tegn» is shown and «Ingen treff» is not. That part is visual and is ticked by the tester. |
| 6 | The Person API rejects too short search text with an error stating the minimum; the minimum (2) is the same in API and frontend | The frontend never sends a short search (AC 4/5), so use **Resend with changes** on a captured search call: change the search text to `2` (REST: the query value; GraphQL: the variable) and click **Resend**. Repeat with `2-` and with `25`. | `2` and `2-` → **HTTP 400** (or a GraphQL error) whose message states the minimum of **2**. `25` → **HTTP 200**. The resent call is labelled **Resent by you**. *(«A test pins it» is checked in Developer Tests / the code review, not here.)* |
| 7 | Visibility rules unchanged: children with Kode 6/7 that the user may not see are not found or revealed by any search | Sign in as a user **without** access. Search the known BirkId and the name of a Kode 6/7 test child. Open each call. | The **Response** does not contain the child. **Data protection** shows no hidden person's fields. **Declared totals** do not reveal it: a `totalCount` larger than the returned list without paging is flagged, because it would reveal that hidden children exist. |

### Evidence to attach

For each AC, **Download → Call (.har)** for the call you checked (or **Copy as cURL**), and attach it to the test run in Manual Testing or to the work item. Downloads contain exactly what the inspector shows: secrets are always masked, and values only if they were on.


## US 52747: masking of search results

*Story (no acceptance criteria written yet; these checks follow the rules in its description):*

- Full access to a child: all relevant information in the search result.
- No access: only general information, possibly masked. The child is marked «begrenset visning».
- No access to a Kode 6/7 child: the child is hidden from the search result. It is shown only to users with the operation **ViewGradertBarn**.

The story notes that **the implemented solution does not mask anything** yet; its acceptance tests fail. The most important thing to test is that masking happens **in the API response**, not only on the screen. A value shown as `•••` on screen but sent in clear text in the response is still disclosed to anyone who opens the browser's developer tools.

### Test users

| User | Access | Expected in the search result |
|---|---|---|
| A | Full access to the test child | All relevant fields, in clear text |
| B | No access to the test child | The child, marked «begrenset visning», with general information only; other fields missing or masked |
| C | No access to a Kode 6/7 child, without ViewGradertBarn | The Kode 6/7 child is not in the result at all |
| D | With ViewGradertBarn | The Kode 6/7 child is in the result |

### How to test

1. Start the proxy, turn on **Show real values**, and sign in as **A**. Search for the test child (by BirkId and by name).
2. Without stopping the proxy, sign out and sign in as **B**. Search the same way.
3. Open the search endpoint and **Compare calls**: A's call against B's call (check **Signed in as** to pick the right ones).
   - **Missing for B** should list the fields B must not see.
   - **Clear for A, masked for B** should list the fields the API masks for B.
   - **Clear in both** must contain only general information. Any personal field here (national id, address, health …) is a **failure**: the data is sent to a user without access.
   - B's item must carry the «begrenset visning» marker.
4. Look at B's call alone, under **Data protection**. Every personal field of the child should be **Masked by app**, **Hashed by app**, **Pseudonymised** or missing. **Clear text** for a field that the screen masks means the masking is only cosmetic: report it as a defect and attach the `.har`.
5. Sign in as **C** and search for the Kode 6/7 child (BirkId and name).
   - The response must not contain it.
   - **Declared totals** must not show a total larger than the list (that would reveal a hidden child).
   - Also check a search that matches the Kode 6/7 child together with ordinary children: the ordinary ones are returned, the hidden one is not, and the count matches.
6. Sign in as **D** and repeat step 5. The Kode 6/7 child must now be in the result.
7. Open **API Quality Review → Seen in real use** (before stopping the proxy). Personal data in clear text in B's or C's calls appears as GDPR findings. Download the report and attach it with the `.har` files.

### What to ask the team before writing acceptance criteria

- Which fields count as "general information" (name? year of birth? municipality?), and which are masked rather than removed?
- What is the masking format (for example `******` or first digits only)? The inspector recognises common formats (`***`, `•••`, `XXXX`, `[REDACTED]`, hashes and opaque ids).
- Must the search response for a user without access contain the masked field, or omit it? Either can be checked with **Compare calls**, but the expected result must be written down.

## Bug 52361: search on Birk-ID finds nothing

*Repro:* searching `B014-0053` gives no hits, while searching the same child's name lists a child with BirkID B014-0053.

1. **Search `B014-0053`** and open the call. In **Request**, check what the app sent:
   - a **name search** instead of a BirkId search (classification wrong, see AC 3), or
   - a changed value such as `BIRKB014-0053` (the old frontend rule `prefix = "BIRK"` from the bug discussion).

   **Response** shows `0 items`.
2. **Search the name** «Test 2 BIRK testesen Kværne» and open that call. **Response** shows the child with `"birkId": "B014-0053"`, so the data exists.
3. **Resend the BirkId call with the value the API should get** (`B014-0053`, unchanged):
   - **The child comes back:** the fault is in the **frontend** (prefix or classification).
   - **Still nothing:** the fault is in the **API or the data**. Check whether the seed data still has the old formats `BIRK-TEST-001` / `BARN-001`, or whether the database was not reset after deploy.
4. Attach both calls (`.har`) to the bug. The developer then sees the exact request and response.

The bug discussion says it was resolved by US 52582, so after the fix the same steps should show a BirkId search with the unchanged value and the child in the response (AC 1 and AC 3).

## Bug 52365: any role gives access to admin functionality

*Problem:* a user with an ordinary role can use admin functionality. Hiding the admin menu is **not** a fix: the API must refuse the call.

### Test users

| User | Role | Expected |
|---|---|---|
| **Admin** | Admin role | Admin calls answer `200` with data |
| **Ordinary** | An ordinary role (e.g. Saksbehandler) | Admin calls answer `403` (REST) or a GraphQL error such as `FORBIDDEN` / `AUTH_NOT_AUTHORIZED`, with **no data** |

### How to test

| # | Step | Expected |
|---|---|---|
| 1 | Start the proxy, turn **Show real values** on, sign in as **Admin** in the proxy browser | |
| 2 | Open each admin page in the menu (Operasjonskatalog, Generelle roller, Barnespesifikke roller, Brukertilgang, Nødtilgang, Revisjonslogg, Plattformversjoner) | Each page's calls appear in Endpoint Discovery |
| 3 | Open one call per admin page | **Roles in the sign-in** shows the admin role; status `200`; the response has data. This is the call you will reuse |
| 4 | **Do not stop the proxy.** Sign out and sign in as **Ordinary** in the same proxy browser | The admin calls you captured stay in the list |
| 5 | Try the admin pages as Ordinary (menu, or type the URL directly) | Note whether the menu hides them. Hidden is fine, but it is **not** the test |
| 6 | On each admin call from step 3, **Resend with changes** without changing anything | The call is sent with your **current** sign-in (Ordinary). The new call is marked **Resent by you** and **Roles in the sign-in** shows the ordinary role |
| 7 | Read the resent call's **Response** | **Pass:** `403`, or GraphQL `errors` with an authorization code and `data` null/empty. **Fail (bug 52365):** `200` with the same data the admin got |
| 8 | **Compare calls**: the admin call vs the resent Ordinary call | **Pass:** the Ordinary call has no data. **Fail:** both contain the same fields and items |
| 9 | Attach both calls (`.har`) and the comparison to the bug | Each `.har` shows the roles of its own sign-in; the token is masked |

**Write actions** (create, change or delete a role, grant emergency access): **Resend** only sends read-only calls (GET/HEAD, GraphQL queries), so it never changes data. Test those by hand as Ordinary on a test record. If the menu is hidden, ask a developer to run the captured call (**Copy as cURL**, with the Ordinary user's token) against dev. Expected: `403` and the record is unchanged.

**Regression:** after the fix, **API Quality Review → Authorization checks** repeats the same check for every admin endpoint with each configured user, so a new admin endpoint without a role check shows up there.

## Bug 52363: TjenesteService fails (blocked by the firewall)

*Problem:* the child page shows «Det skjedde en teknisk feil» for *Gjeldende tiltak / opphold*. The call `POST /api/tjeneste/graphql/` failed. The cause was a **WAF policy** (the firewall in front of the API) that blocked the request; the fix was an exclusion in the Terraform script. The app itself was fine, which is why the error was hard to find.

### How to test

| # | Step | Expected |
|---|---|---|
| 1 | Start the proxy and sign in. Values may stay off: the firewall verdict does not need them | |
| 2 | Open a child (for example «Test 2 BIRK testesen Kværne») so the page loads *Gjeldende tiltak / opphold* | Endpoint Discovery lists `POST /api/tjeneste/graphql/` with its GraphQL operation |
| 3 | Open the latest call of that endpoint | **Before the fix:** status `403` and **Who answered: Blocked before it reached the API**, naming the firewall (e.g. *Azure Front Door firewall (WAF)* or *Azure Application Gateway*), the evidence (*The error page says “the request is blocked”*, *Server: Microsoft-Azure-Application-Gateway/v2*) and the **reference** (`x-azure-ref: …`). **After the fix:** status `200`, GraphQL **data** present, no **Who answered** panel |
| 4 | If it is blocked: **Copy** the reference and the time, **Download** the call as `.har` and attach both to the bug | The platform team finds the exact WAF rule in the firewall log with the reference |
| 5 | Open **Request → GraphQL query and variables** | Shows what the firewall reacted to (query text, ids with special characters). Put it in the bug so the exclusion can be narrow |
| 6 | After the Terraform exclusion is deployed: **Resend with changes** on the same query, unchanged | `200` with data, no **Who answered** panel. The resent call proves the fix without clicking through the app |
| 7 | Repeat step 2 for a few other children (different ids and names) | All `200`. A block for only some children means the exclusion is too narrow |

**How to tell the cases apart in the inspector:**

| You see | Meaning | Who fixes it |
|---|---|---|
| **Blocked before it reached the API** | Firewall (WAF) rule | Platform team (Terraform / WAF exclusion) |
| **Gateway could not reach the API** (502/503/504) | The API is down, restarting or too slow | Platform / developers |
| **Not the API's answer** (web page instead of data) | Something in front of the API answered | Platform team |
| `403` with JSON and no **Who answered** panel | The API refused: authorization (see bug 52365) | Developers |
| `200` with GraphQL `errors` | The API answered with an error | Developers |

**API Quality Review → Seen in real use** lists every blocked call as a finding (*Blocked by firewall*), so a WAF block in another part of the app is found without someone hitting it by chance.

## Where the verdicts are

The inspector shows **facts**. **API Quality Review → Seen in real use** judges the same captured calls:

- **Security:** headers, CORS, cookies, secrets in URL or body, leaked internals
- **Performance:** server wait and size against the environment's thresholds, and per-endpoint statistics
- **GDPR / personal data:** national identity numbers, names, addresses, special categories, personal data in a URL or in a cacheable response
- **Database load:** unbounded lists without paging, repeated identical calls (N+1), write bursts, deep GraphQL nesting
- **Reachability:** calls blocked by the firewall (WAF), gateway errors, and web pages returned instead of API data

Resent calls are never counted there.
