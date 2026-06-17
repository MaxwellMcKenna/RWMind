# RWMind — generative AI minds inside RimWorld

RWMind is an **early-stage, experimental** RimWorld 1.6 mod that gives colonists **LLM-driven minds**. Each
colonist perceives the world, keeps a memory stream, retrieves relevant memories, and chooses its own action
from a small set — and the game engine decides whether those choices keep it alive. There is **no central
strategy planner**; each colonist decides for itself.

> **Honest status (read this first).** This is a *prototype*, not a finished system. The goal below is the
> aspiration; the **[Honest scope](#honest-scope--what-actually-works-today)** section states plainly what
> works today versus what is still missing. A self-audit puts the current build at roughly **a quarter of the
> full vision** — the foundation runs and is verified live, but reflection, planning, strategic survival,
> wipe-proof 24/7 operation, and a rigorous emergence test are **not built yet.**

> Design intent: *tune the world, not the minds.* The mod creates only **bounded, reversible** work
> (designations / blueprints / bills / jobs) that colonists choose to perform through RimWorld's think-tree,
> where engine priority is the veto. (One disclosed exception: a background routine un-forbids dropped food,
> a colony-wide convenience, not a per-colonist decision.)

## Why it's interesting

Prior "AI agent society" demos (Smallville, AI Town, Project Sid) had **no real stakes** — agents couldn't die and
the world never pushed back. RimWorld is a brutal, deterministic survival sim, so RWMind is built to *explore* a
sharper question (the rigorous experiment to actually answer it is still future work — see Honest scope):

> When LLM agents face genuine survival selection — where being wrong means death, not an awkward moment — do they
> show real adaptive intelligence, or just recombine plausible-sounding training-data behavior that then fails?

A ground-truth fitness function (who survives) that no amount of eloquent narration can fake.

## How it works

| Layer | File(s) | What it does |
|---|---|---|
| **Perception** | `Perception.cs` | First-person, salience-filtered "what I sense now." **Drive-gating**: a critical need (hunger/bleeding/hypothermia) floods and dominates cognition. **Empathic**: others' emergencies become perceptible so rescue can emerge. |
| **Memory** | `LLMMindStore.cs`, `PawnMind.cs`, `OllamaClient.cs` | Per-colonist memory stream seeded from real backstory + play-log events. Retrieval scores memories by **embedding relevance + recency + a (currently fixed) importance weight** via local Ollama embeddings (`nomic-embed-text`), with a recency fallback. *(Not yet: LLM-rated importance, reflection/consolidation — see Honest scope.)* |
| **Cognition** | `GameComponent_RWMind.cs`, `LLMClient.cs` | Each colonist asks an LLM (DeepSeek) for a `THOUGHT` + `ACTION` from a snapshot of perception + relationships + retrieved memory. Async; never blocks the main thread. |
| **Behavior** | `JobGiver_LLMIntent.cs`, `StewardActions.cs` | Enacts the chosen action as a bounded job the colonist performs: hunt, gather wood, build a fire, cook, tend the wounded, or approach someone. Inserted below survival reflexes in the think-tree. |
| **24/7 harness** | `AutonomyController.cs`, `CameraDirector.cs`, `ExperimentObserver.cs` | Runs unattended (no tutorial, no auto-pause, dialogs auto-dismissed); an auto-cinematographer follows the action; a full experiment log (census + downed/recovered/death/threat/milestone) is written to `RWMind_events.jsonl`. |
| **Show & science** | `chronicler/`, `verify/` | A live **chronicler** turns the real event stream into watchable narration; **emergence metrics** quantify grounded cognition; a **verification monitor** ticks off a coverage checklist over a full run. |

## Honest scope — what actually works today

**Works and is verified running in-game:**
- Per-colonist LLM cognition loop (perceive → retrieve memory → one thought + one action), async, no main-thread stalls.
- Grounded perception with drive-gating (a critical need dominates the prompt) and awareness of others' emergencies.
- Embedding-based memory retrieval (Ollama), with recency fallback.
- Bounded actions that execute: approach/socialize, hunt, gather wood, build a campfire, cook, tend the wounded.
- Unattended basics: no tutorial, no auto-pause, auto-dismiss of common popups; an auto-follow camera; an event log.

**Not built yet (the honest gaps — contributions welcome):**
- **Reflection & planning** — no synthesis of memories into higher-level beliefs; no multi-step goals (the Stanford
  "Generative Agents" architecture's signature features). Today's mind is largely reactive.
- **LLM-rated memory importance** and reflective consolidation (importance is currently a fixed constant).
- **A coordination/leadership channel** — agents can't yet propose plans, delegate, follow, or form roles, so
  emergent leadership has no substrate.
- **Strategic survival** — no farming, walls/shelter, clothing/heaters, butchering, stockpiles, or organized
  defense. A colony leans heavily on RimWorld's built-in work AI and will struggle to survive long-term unattended.
- **Wipe-proof 24/7** — there is no auto-restart when a colony dies, and several blocking dialog/letter types
  aren't handled, so true unattended operation isn't there yet.
- **A rigorous emergence test** — current metrics are heuristic text proxies; there is no baseline control or
  counterfactual-world discriminator, so claims about "emergence vs. recombination" are not yet supported by data.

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
