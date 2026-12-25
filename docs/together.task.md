# Task: working together, with people and with AI agents

## 1. Goal

Two or more people, and AI agents, work in one project at the same time. Nothing gets lost or mixed up. Everyone sees who does what. An agent can work on its own, and the user takes over what it has made.

All of it was done on 2026-12-24. A day later agents got owners, levels and proposals of their own, so what is said here about agents is as it is now. How it works is in [sessions.md](sessions.md) and [scripting.md](scripting.md#ai-agents). What is left is at the [end](#5-what-is-left).

## 2. Decisions

1. The way it is made stays: a process of its own that keeps a log, and a full copy of the project in each window.
2. There is still no port in the network. Another computer comes in through `ssh`.
3. All who can reach a session are the same user of the computer. So rights are there against mistakes, and are no lock against an attacker. The process of the session checks them, and not only the window.
4. Nobody is asked to do something once more because somebody else was faster. What cannot be kept is told, with what it was.
5. An agent works in a session only, and belongs to the person who has invited it. Its level says what it may do without a question. What needs a yes waits until a person gives it in the window.
6. An agent works either in the project itself, or makes a proposal: a draft that belongs to it. Its level says which.

## 3. Tasks

Each one ends with green tests.

### Task 1. Nothing is there twice
- [x] The counter of the numbers never goes down, also not with undo.
- [x] A step that would bring in an identifier that is there already is taken back and told.
- [x] While others are in the session, each one counts in steps of their own, so that two new things never get the same identifier or number.
- [x] Two make something new at the same moment: both stay. If both took the same address, the second gets the next free one and is told.
- [x] Two bring in products at the same moment: both products are there.
- [x] The random tests look for things that are there twice.

### Task 2. The window does not wait, and a broken line heals
- [x] A step goes out by itself. Steps that are on their way wait in a list, and are done again on top of what others did.
- [x] When the line breaks, the user goes on working. The program connects again by itself and sends what was done meanwhile.
- [x] When the process of the session has gone, it is started again from its log.
- [x] It is seen at the bottom of the window whether all steps have arrived.

### Task 3. The same thing in two hands
- [x] Somebody changes a value that you have just changed: you are told who, what, and both values, and can put yours back.
- [x] Text that is being typed stays when changes of others come in.
- [x] Somebody deletes what you have open: the page says so, and nothing that you do there gets lost without a word.

### Task 4. The log
- [x] It is forced to the disk, at least once in a second.
- [x] For a project with a password it is encrypted.
- [x] On Windows the folder of the sessions is checked, also when it was there before.

### Task 5. Who does what
- [x] A panel **Session**: who is there, where they are, what they do now. A press goes there.
- [x] The list of steps with time, name and description.
- [x] A step of somebody else can be taken back, also when they have left. What was changed after it stays, and the panel says what that is.
- [x] Each person has a colour, in the tree and in the tables.

### Task 6. Rights
- [x] For each one in the session: only look, make drafts, or work. For each agent also what it may do on the bus.
- [x] Questions of an agent about the bus come up in the window: each value, each download, each reset, another connection. The answer can be "yes, and do not ask again" for downloads.
- [x] When nobody answers, nothing is done, and the question waits.

### Task 7. Drafts
- [x] A draft begins with the project as it is now. It has a log of its own, and no file and no bus connection.
- [x] The user can open a draft like a project, look at it and change it.
- [x] **Take over** shows what is different, with what both have changed, and takes all of it or a part. It is one step for undo.
- [x] After that the draft can go on from the new state, or it is thrown away.
- [x] What an agent proposes is a draft too. It can be accepted, accepted in parts, or rejected with a reason that the agent gets to read.

### Task 8. Inviting an agent
- [x] **Session**, **Invite an AI agent…**: the session begins by itself, the window shows the line to copy, and says when the agent is there.
- [x] Several agents have different names with those of their owners in them, and each can have a proposal.

### Task 9. From another computer
- [x] `--attach house@computer`, and the same in the menu. The program is started there over `ssh` and passes the session on.
- [x] Saving writes the file on the computer of the session.
- [x] When `ssh` needs a password or the program is not found there, the message says what to do.

### Task 10. Tests and documents
- [x] Random work of four at once: edits, undo, taking back steps of others, products, broken lines, a slow line. At the end all have the same, and nothing is there twice.
- [x] The same with processes of their own instead of objects in a test.
- [x] An agent makes a proposal while a person changes the project, and the result is taken over.
- [x] `docs/sessions.md`, `docs/scripting.md` and `docs/workbench.md` say how it works now.

## 4. Not in this task

- A server in the network with accounts of its own.
- Rights that hold against somebody who wants to get around them.
- Two people who type in the same text box letter by letter.

## 5. What is left

- A session was tried between Linux and Windows in both directions, and from Linux to macOS. From macOS to another computer it was not.
- Claude Code itself was not invited yet. A program that speaks the same protocol was.
- An app does not know who is in the session. It sees an ordinary project.
