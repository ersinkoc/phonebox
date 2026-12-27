# Task board with Linear

The **Task board** widget can show your Linear issues: the ones that are assigned to you and not done, by due date, overdue
ones first in red, each with its identifier, status and priority.

It is read-only. The agent only reads; it never creates, changes, moves or comments on anything in Linear.

## Set it up

1. In Linear, open **Settings › Security & access** and create a **personal API key**. If Linear lets you choose what the key
   may do, give it **Read** only: PhoneBox needs nothing more.
2. In **Settings › General › Linear**, turn on **Connect Linear** and paste the key.
3. Save, add a **Task board** widget (Web & data) to a page, and set its **Source** to **Linear**.

A key belongs to one Linear workspace, so the list has the issues of that workspace.

## What it reads, and what reaches the phone

- Every 5 minutes, only while Linear is on and a Task board widget with Linear as its source is on an enabled page, the agent
  sends one fixed query to `https://api.linear.app/graphql`: the issues assigned to you whose state is not completed, canceled
  or duplicate. Linear takes queries as `POST` requests only; the query is a constant in the agent, and nothing in it can
  change an issue. It reads at most 200 issues in at most 5 requests. One reading serves every phone.
- The key goes to that address only, and redirects are not followed. It is write-only: the settings page never shows it again,
  and it never reaches the phone, the log or an error message.
- The phone gets, for each issue: the identifier, title, status, priority and due date. Never the description, comments,
  other people or the issue's address.
- After Linear refuses the key, the issues leave the phone and nothing is asked again until you change the key (or restart the
  agent). After any other failure the agent tries again 1 minute later, then after 2, 4, 8 and 15 minutes, or later when
  Linear asks for it (a day at most).

## Open an issue on the PC

**Open issues on the PC** (off by default) is an option of each widget: a tap opens the issue in the computer's browser. The
phone sends only the issue's identifier and a random id of the list it is on; the agent opens the address Linear gave for it,
only if that is on `https://linear.app`, that widget's option is on, the list is still the current one and the issue is in it.

## Turning it off

Before you go back to a PhoneBox version without Linear, remove the widget or choose another source for it: an older version
does not know this source and takes the widget for a Trello board.

Turn off **Connect Linear**, remove the key, or remove the widget. The previous key stays in `config.json.bak` until the next
save, so to retire a key, delete it in Linear's settings.
