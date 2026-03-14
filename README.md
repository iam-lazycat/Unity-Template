# Unity Template 🎮
*by Lazy Cat*

A personal Unity URP foundation template — built once, reused across every project. Includes pre-configured systems, folder structure, and tools so every new project starts from a solid base instead of scratch.

---

## What's Inside

### 🧍 Player
| Script | Description |
|---|---|
| `FirstPersonCamera` | Camera controller with mouse look |
| `FirstPersonController` | Character movement and input handling |
| `MovementSettings` | ScriptableObject for speed, jump, gravity tuning |
| `PlayerAnimatorController` | Animator integration for player states |
| `StaminaSystem` | Sprint stamina with regen logic |
| `IK/` | Inverse kinematics setup folder |

### ⚙️ Game Systems
| Folder | Description |
|---|---|
| `Audio System` | Centralized audio management |
| `Dialog System` | Dialogue triggering and flow |
| `Interaction System` | E-key / focus-based interaction framework |
| `Inventory System` | Item pickup and inventory management |
| `Trigger System` | Zone-based trigger logic |

### 🔘 Interactables
| Script / Folder | Description |
|---|---|
| `ButtonInteractable` | Pressable button interaction |
| `FocusInteractable` | Look-at / focus-based interaction |
| `Doors/` | Door open/close logic |
| `Switch/` | Toggle switch interactables |
| `World/` | General world interactable objects |

### 🛠️ Tools
| Folder | Description |
|---|---|
| `Better Unity` | Quality of life Unity editor extensions |
| `Debug System` | In-game / editor debug utilities |
| `Gradient Generator` | Utility for generating gradient assets |
| `Physics Baker` | Physics baking helpers |

### 🖼️ Utilities / Rendering
| Folder | Description |
|---|---|
| `FullScreenBlur/` | URP full-screen blur render feature |

---

## How to Use This Template

### Starting a New Project
1. Clone or download this repo
2. Open in Unity (see Unity version below)
3. Delete or keep what you need
4. Build on top of the existing systems

### GitHub Desktop
1. Click **File → Clone Repository**
2. Choose this repo
3. Open in Unity Hub

---

## Unity Info

| Setting | Value |
|---|---|
| **Render Pipeline** | URP (Universal Render Pipeline) |
| **Multiplayer Ready** | Structured for easy Mirror / NGO integration |
| **Unity Version** | *(update this when you start a project)* |

---

## Multiplayer Notes

This template is structured with multiplayer in mind:
- Player systems are component-based — easy to attach `NetworkBehaviour` later
- `PlayerVisibility` pattern supported — local player shadow-only, remote players fully visible
- No hardcoded singleton abuse — systems are designed to be owned by a `NetworkManager`

---

## Projects Using This Template

| Project | Description | Status |
|---|---|---|
| Requiem | Co-op psychological horror / investigation game | 🔨 In Development |

---

## Author

**Lazy Cat** — solo dev, building games one system at a time.
> This template is maintained by Lazy Cat and used as the base for all personal Unity projects.
