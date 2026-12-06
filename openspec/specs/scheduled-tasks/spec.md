# scheduled-tasks Specification

## Purpose
Lets the assistant wake up on a schedule while the app is running and do work on its own: check every evening that the
long-term memory kept what each person said that day, and run instructions the user scheduled, then tell the user what it
found.

## Requirements

### Requirement: Task list
The app SHALL keep a list of scheduled tasks, remembered between runs on this computer. Each task SHALL have a name, a
kind (the built-in memory check, or an instruction), a schedule, whom it is for (a recognised person, the shared guest, or
nobody), whether it is on, and its last run (time and outcome). Task ids SHALL stay the same when a task is renamed.

#### Scenario: Remembered between runs
- **WHEN** the user creates the task « Météo du matin » daily at 7 h and restarts the app
- **THEN** the task is still listed with the same schedule and its next run at 7 h

### Requirement: Schedules
A task's schedule SHALL be one of: once at a date and time; every day at a time; on chosen weekdays at a time; every N
hours (1 to 24) from a start time. Times SHALL be in the computer's local time. The app SHALL compute and show each task's
next run. A « once » task SHALL turn itself off after it ran.

#### Scenario: Weekdays
- **WHEN** a task runs on Monday, Wednesday and Friday at 18 h and it is Tuesday 9 h
- **THEN** its next run is Wednesday 18 h

#### Scenario: Once
- **WHEN** a « once » task ran
- **THEN** it is turned off and has no next run

### Requirement: Runs while the app runs
Tasks SHALL run only while the app is running, window shown or in the notification area. A task whose time passed while
the app was closed SHALL run once at the next start, after the start-up checks, however many times it was missed. A run
SHALL never start twice for the same scheduled time.

#### Scenario: Missed overnight
- **WHEN** the memory check is set for 23:30, the app was closed from 22 h to 8 h, and the user starts it at 8 h
- **THEN** the memory check runs once, for the day of the missed time

### Requirement: Runs when the app is quiet
A due task SHALL wait while a recording, an answer, a reading aloud, a replay, a voice registration or an onboarding is
in progress, and start once the app is quiet. While a task runs, a question asked by the user SHALL be answered as usual
and SHALL NOT be delayed by more than the task's current model call. Only one task SHALL run at a time.

#### Scenario: User talking at the due time
- **WHEN** a task is due while the assistant is answering a question
- **THEN** the task starts after the answer has been spoken

### Requirement: Scheduled tasks setting
Réglages SHALL have a « Tâches programmées » option, on by default, shared by the computer and remembered between runs.
When it is off, no task runs and no missed run is caught up later.

#### Scenario: Turned off
- **WHEN** « Tâches programmées » is off at 23:30
- **THEN** the memory check does not run, and does not run when the option is turned back on the next morning

### Requirement: Built-in memory check
The app SHALL have a built-in task « Vérifier la mémoire », on by default, every day at 23:30, which the user can move,
turn off or run now, but not delete. For the day it checks, for each person who spoke (each recognised person, and the
shared guest for unrecognised voices), it SHALL compare that person's questions of that day, from the saved
conversations, with that person's notes in the memory. Questions from the control point and the app's own checks SHALL
be left out.

#### Scenario: Each person checked in their own memory
- **WHEN** François, Maxime and an unrecognised visitor spoke today
- **THEN** the check compares François's questions with his memory, Maxime's with hers, and the visitor's with the shared
  guest memory

#### Scenario: Cannot be deleted
- **WHEN** the user tries to delete « Vérifier la mémoire »
- **THEN** it is refused; the user can only turn it off or move it

### Requirement: Memory check corrections
The memory check SHALL add to the person's memory each lasting fact they stated that has no matching note, and remove
each note stored that day that only logs a question, repeats the assistant's words, copies another note, or states
something the person did not say. It SHALL never remove a note stored on an earlier day, SHALL make at most 20 changes per
person per run, and with the memory unreachable SHALL fail without changing anything.

#### Scenario: Missed fact added
- **WHEN** Maxime said « Mon chien s'appelle Pistache » today and her memory has no note about a dog
- **THEN** the check adds a note that her dog is called Pistache to Maxime's memory and lists it in its report

#### Scenario: Noise removed
- **WHEN** a note stored today says « The user asked what time it is in Tokyo »
- **THEN** the check removes it and lists the removal in its report

#### Scenario: Old notes kept
- **WHEN** a note from last week looks like noise
- **THEN** the check leaves it and may mention it in its report

#### Scenario: Nobody spoke
- **WHEN** no exchange was saved that day
- **THEN** the check makes no model call and reports that there was nothing to check

### Requirement: Instruction tasks
A task of kind instruction SHALL hold a sentence written by the user. At run time it SHALL be answered as a typed question
from the task's person would be: their assistant identity and settings, memory, web search, page reading and notebooks as
that person has them on, without conversation history. It SHALL store nothing in the long-term memory. When web search
needs a confirmation, it SHALL run without asking.

#### Scenario: Morning weather
- **WHEN** the task « Donne-moi la météo de Québec pour aujourd'hui » runs at 7 h for François
- **THEN** the answer is produced with a web search in François's assistant identity, and no memory is stored from it

### Requirement: Task results
Each run SHALL be saved as an exchange in a dedicated conversation titled « Tâches »: the task's name and the time as the
question, its result or failure reason as the answer. For the memory check, the result SHALL list per person the notes
added and removed, or say that all was in order. The conversation SHALL be listed like any other, and deleting it SHALL
not delete the tasks.

#### Scenario: Result saved
- **WHEN** the memory check added one note and removed two
- **THEN** the « Tâches » conversation gets an exchange listing the added note and the two removed ones

### Requirement: Result delivery
When a run ends, the app SHALL show a Windows notification from its notification-area icon with the task's name and the
result's first line. When someone is there (the window is shown, the app is not asleep, nobody is talking and reading
aloud is on), the assistant SHALL also say the result at once, in the task's person's voice, and the result is read.

#### Scenario: Present
- **WHEN** an instruction task ends while the window is shown and nobody is talking
- **THEN** its result is spoken at once and is not mentioned again later

### Requirement: Unread results told later
A result not said at once SHALL stay unread. The next time that person (or anyone, for a task for nobody) speaks to the
assistant, it SHALL first say in one sentence that tasks ran and what they found, then answer. A result SHALL be
mentioned once.

#### Scenario: Away overnight
- **WHEN** the memory check ran at 23:30 with the window hidden, and François asks a question the next morning
- **THEN** the assistant first says « Cette nuit, j'ai vérifié ta mémoire : une note ajoutée. », then answers

### Requirement: Tâches view
Outils SHALL have a « Tâches » view listing each task with its name, schedule, person, next run, last run and outcome. The
user SHALL be able to add an instruction task, edit a task, turn it on or off, delete it after a confirmation (not the
memory check), and « Lancer maintenant ». Opening a task's last result SHALL open its exchange in the « Tâches »
conversation.

#### Scenario: Run now
- **WHEN** the user clicks « Lancer maintenant » on « Vérifier la mémoire » at 15 h
- **THEN** the check runs for today as soon as the app is quiet, and its next scheduled run stays 23:30

### Requirement: Create a task by voice
When the user asks the assistant to do something at a time or on a repeating schedule (« Chaque soir à 22 h, résume-moi
ma journée »), the assistant SHALL repeat the task it understood with its schedule and person and ask for confirmation.
After « oui » it SHALL create the task for the person speaking; after « non » or anything else it SHALL create nothing. A
request it cannot place on a schedule SHALL get a question asking when.

#### Scenario: Created after yes
- **WHEN** François says « Tous les lundis à 8 h, rappelle-moi de sortir les poubelles » and then « oui »
- **THEN** a task for François runs every Monday at 8 h with that instruction, and is listed in « Tâches »

#### Scenario: Declined
- **WHEN** the assistant repeats the task and the user answers « non »
- **THEN** no task is created

### Requirement: Conversations kept for the memory check
While « Tâches programmées » and the memory check are on, a conversation SHALL NOT be deleted until 24 h after its newest
exchange, so the night's check can reread it. Deleting it earlier SHALL be refused with the time it becomes possible;
« Tout supprimer » SHALL delete the other conversations and say how many were kept. The « Tâches » conversation SHALL not
be held back. With the option or the check off, nothing SHALL be held back.

#### Scenario: Deleting today's conversation
- **WHEN** the user deletes a conversation whose last exchange was an hour ago
- **THEN** it is refused, naming the time it can be deleted, and the conversation stays

#### Scenario: Tout supprimer
- **WHEN** the user deletes all conversations and one has an exchange from this morning
- **THEN** the older conversations are deleted and the app says one recent conversation was kept
