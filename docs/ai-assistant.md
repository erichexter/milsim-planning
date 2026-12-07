# Use BLUFOR Planning with an AI assistant

BLUFOR Planning has an MCP server, so a faction leader can hand the setup of a side to an AI assistant:
Claude, ChatGPT, or any other client that speaks the Model Context Protocol.

- **Server URL:** `https://blufor.hexception.com/plan/mcp` (Streamable HTTP)
- **Sign-in:** your BLUFOR account, the same one you use for Planning and Tracking.

The assistant acts as you. It sees only the plans you can see and can do only what you can do in the
browser: it goes through the same permission checks as the web app.

## Connect

### Claude (claude.ai, Claude Desktop)

Settings › Connectors › Add custom connector. Name it "BLUFOR Planning" and paste the server URL. Claude
opens the BLUFOR sign-in page; sign in and allow access. The connection then appears in your BLUFOR
account's token list as a named token.

### Claude Code

```
claude mcp add --transport http blufor-planning https://blufor.hexception.com/plan/mcp
```

Run `/mcp` in Claude Code to sign in.

### ChatGPT

Settings › Connectors › Create (needs a plan with custom connectors and developer mode). Use the server
URL and sign in with your BLUFOR account when ChatGPT asks.

### Other MCP clients, or a client without OAuth

Make a token in BLUFOR Planning: Settings › API tokens › New token. Give it a name you will recognize
(for example "Claude on my laptop") and choose **Read** (look only) or **Write**. Send it as
`Authorization: Bearer bpt_…`. The token is shown once; keep it like a password. It works only for the
MCP server, it stops working after 90 days, and Revoke stops it on the next call.

A BLUFOR Tracking API token (Tracking Settings › API tokens, `bft_…`) works too, but it also reaches
every Tracking route. Prefer the Planning token when the assistant only sets up plans.

## What it can do

Today:

- `whoami`: which account the assistant acts for.
- `list_my_plans`: the sides you lead, help plan, or play in.
- `create_faction_plan`: a new plan from the event facts and your side's settings. With co-leader addresses
  it shows a preview first and invites nobody until you confirm.
- `import_roster`: your roster from a pasted sheet, a form export, a names-only list, or a CSV or Excel
  file. It is a dry run by default and stores nothing. Importing needs `apply=true` and your confirm. It
  emails nobody, and the assistant never sees phone numbers, order numbers or payment details.
- `set_map`: the AO, the grid, the base layer, and the points and zones with who sees each one. The lists
  of points and zones replace the saved ones. "Leaders" points and zones stay in Planning. If one part is
  refused, nothing changes.
- `validate_map`: the map rows of the send check. These are the AO, the tile test, the map pack size and
  the name limits, and what is not sent. A read-only token gets the last tile test and does not run a new
  one.

Next (M1): set units and move players, write briefing sections, set
radio nets from the legal channel lists, draft an announcement, check send readiness, and send your side
to Tracking.

Staff can see every change and every assistant call on a plan in its activity, marked "via AI assistant
(token name)".

## Safety

- **You confirm the big steps.** Anything that emails players, sends to Tracking, withdraws your side, or
  changes who has access returns a preview and a confirm token first. Nothing happens until a second call
  with that token. Read the preview before you tell the assistant to go ahead.
- **Some things need you, in a browser.** An assistant cannot confirm an email address and cannot give
  itself or anyone else co-leader rights.
- **Everything is logged.** Each change appears in the plan's activity log as "via AI assistant
  (token name)".
- **Calls are rate limited** per account, so a looping assistant stops quickly.
- **Revoke at any time.** Remove the token (or the connected app) in Settings and the assistant loses
  access at once. A Planning token stops on the next call; a Tracking token within a minute.

## Example prompt

> Set up Raven for OP: KESTREL RIDGE. The event is Sat Dec 12 to Sun Dec 13, 2026 at Kestrel Ranch
> (Central time). My side is Task Force Raven, BLUFOR, teal, cap 200; the other side is just OPFOR.
> Here is my Discord list: [paste]. Import it as places to claim (names now, emails later), show me the
> preview first, and do not email anyone.

The assistant should answer with the preview (how many players, how many places to claim, callsigns that
need a fix) and wait for your go-ahead.
