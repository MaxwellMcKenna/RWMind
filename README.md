# RWMind — generative AI minds inside RimWorld

RWMind is a RimWorld 1.6 mod that gives colonists **LLM-driven, autonomous minds** and runs the colony as a
24/7, unattended experiment. It is not "an AI that plays RimWorld." Every colonist is an independent agent that
**perceives, remembers, reflects, forms its own intent, and acts** — and the game engine is the ground truth that
rewards or kills those choices. There is **no central controller**: coordination, leadership, specialization, and
care either *emerge* from the agents, or they don't — and that's the result we measure.

> Design law: **tune the world, never the minds.** Nothing is scripted. The mod only ever creates *bounded,
> reversible* work (designations / blueprints / bills / jobs) that colonists choose to perform through RimWorld's
> own think-tree, where engine priority is the only veto. The simulation, not a script, decides who lives.

## Why it's interesting

Prior "AI agent society" demos (Smallville, AI Town, Project Sid) had **no real stakes** — agents couldn't die and
the world never pushed back. RimWorld is a brutal, deterministic survival sim, so RWMind tests a sharper question:

> When LLM agents face genuine survival selection — where being wrong means death, not an awkward moment — do they
> show real adaptive intelligence, or just recombine plausible-sounding training-data behavior that then fails?

A ground-truth fitness function (who survives) that no amount of eloquent narration can fake.

## How it works

| Layer | File(s) | What it does |
|---|---|---|
| **Perception** | `Perception.cs` | First-person, salience-filtered "what I sense now." **Drive-gating**: a critical need (hunger/bleeding/hypothermia) floods and dominates cognition. **Empathic**: others' emergencies become perceptible so rescue can emerge. |
| **Memory** | `LLMMindStore.cs`, `PawnMind.cs`, `OllamaClient.cs` | Per-colonist memory stream seeded from real backstory + play-log events. **Relevance-ranked retrieval** (relevance × recency × importance) via local Ollama embeddings (`nomic-embed-text`), with a recency fallback. |
| **Cognition** | `GameComponent_RWMind.cs`, `LLMClient.cs` | Each colonist asks an LLM (DeepSeek) for a `THOUGHT` + `ACTION` from a snapshot of perception + relationships + retrieved memory. Async; never blocks the main thread. |
| **Behavior** | `JobGiver_LLMIntent.cs`, `StewardActions.cs` | Enacts the chosen action as a bounded job the colonist performs: hunt, gather wood, build a fire, cook, tend the wounded, or approach someone. Inserted below survival reflexes in the think-tree. |
| **24/7 harness** | `AutonomyController.cs`, `CameraDirector.cs`, `ExperimentObserver.cs` | Runs unattended (no tutorial, no auto-pause, dialogs auto-dismissed); an auto-cinematographer follows the action; a full experiment log (census + downed/recovered/death/threat/milestone) is written to `RWMind_events.jsonl`. |
| **Show & science** | `chronicler/`, `verify/` | A live **chronicler** turns the real event stream into watchable narration; **emergence metrics** quantify grounded cognition; a **verification monitor** ticks off a coverage checklist over a full run. |

## Setup

1. **RimWorld 1.6** installed.
2. **Build the mod** (.NET SDK with `net472` targeting). Point the build at your game's `Managed` folder via the
   `RIMWORLD_MANAGED` environment variable (or edit `mod/RWMind/Source/RWMind.csproj`):
   ```bash
   cd mod/RWMind/Source
   dotnet build -c Release -o ./bin
   cp ./bin/RWMind.dll ../Assemblies/RWMind.dll
   ```
3. Drop the `mod/RWMind` folder into your RimWorld `Mods/` directory and enable it.
4. **DeepSeek API key** (for cognition): create
   `<RimWorld Config folder>/RWMind_deepseek_key.txt` containing only your key. **It is read at runtime and is
   never stored in this repo.** The chronicler scripts also accept a `DEEPSEEK_API` environment variable.
5. **Ollama** (for memory relevance retrieval): run Ollama locally and `ollama pull nomic-embed-text`. If Ollama
   is unavailable, memory gracefully falls back to recency-only.

## What is NOT in this repo

- **Decompiled RimWorld game code** — that is Ludeon Studios' proprietary, copyrighted code and is excluded
  (`.gitignore`). RWMind only *references* the game's assemblies at build time; it never redistributes them.
- **Any API key or credential** — keys live outside the repo and are read at runtime.

## Status

Experimental / research work-in-progress. Built and verified against RimWorld 1.6.x. Expect rough edges.

## License

MIT — see [LICENSE](LICENSE). (Applies to RWMind's own code only, not to RimWorld or any game asset.)
