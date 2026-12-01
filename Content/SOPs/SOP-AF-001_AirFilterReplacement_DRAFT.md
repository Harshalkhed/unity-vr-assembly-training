# SOP-AF-001 — Air Filter Removal and Reinstallation

> **DRAFT — NOT APPROVED.** Written to give the training content a concrete, traceable procedure to build against.
> It was drafted from the simulation steps in `Assembly_001` (remove bolt → cover → filter; reinstall in reverse), **not** from a
> manufacturer manual. Everything in **[SME: …]** brackets is a placeholder an SME must supply or correct before approval.
> The same content exists as data in `SopSamples.AirFilter()` and is what the validator checks the simulation against.

| Field | Value |
|---|---|
| SOP ID | `SOP-AF-001` |
| Title | Air Filter Removal and Reinstallation — Atlas Copco G75 compressor air filter, generator-mounted |
| Revision | `0.1` |
| Status | **Draft** |
| Owner | [SME: name / role] |
| Approver | [SME: name / role] — required before Approved |
| Effective date | [SME: date] — required before Approved |
| Supersedes | none |
| Source documents | [SME: manufacturer manual section / internal work instruction number] |

## Purpose and scope
Replace the compressor air filter element safely and correctly, without letting foreign objects reach the intake and without damaging the
housing. Applies to planned maintenance of the generator-mounted unit with the machine **stopped and isolated**. It does not cover
filter-condition diagnosis, intake duct work, or any task requiring the machine to run.

## Prerequisites
1. The machine is stopped and has cooled to a safe-to-touch temperature. [SME: cooling time / temperature]
2. A replacement filter element of the correct part number is available. [SME: part number]
3. The work area around the housing is clean, with a clear surface to set parts down on (the parts tray).
4. The technician is trained and authorised for lock-out / tag-out on this unit.

## PPE
| ID | Item | Mandatory |
|---|---|---|
| `PPE-01` | Safety glasses | Yes |
| `PPE-02` | Work gloves (cut-resistant) | Yes |
| `PPE-03` | Dust mask (FFP2 or better) | Yes — [SME: confirm class] |
| `PPE-04` | Safety footwear | Yes |

## Tools and materials
| ID | Tool | Specification |
|---|---|---|
| `TOOL-01` | Socket / spanner for the cover retaining bolt | [SME: size] |
| `TOOL-02` | Torque wrench | [SME: range] |
| `TOOL-03` | Lint-free cloth | for wiping the housing seat (not simulated) |

## Hazards
| ID | Hazard | Severity | Control |
|---|---|---|---|
| `HAZ-01` | Unexpected start-up / stored energy | **Critical** | Isolate and lock out; verify zero energy before opening (`SOP-02`); remove lock-out only after final verification (`SOP-11`) |
| `HAZ-02` | Hot surfaces | Medium | Allow to cool; wear gloves (`SOP-01`) |
| `HAZ-03` | Dust / particulate from the used element | Medium | Dust mask; remove the element gently, do not tap or blow it out (`SOP-01`, `SOP-06`) |
| `HAZ-04` | Foreign object entering the intake (bolt, tool, debris) — equipment damage | High | Clean around the housing before opening, set removed parts on the tray, inspect the housing, final tool/part count (`SOP-03`, `SOP-04`–`06`, `SOP-07`, `SOP-11`) |
| `HAZ-05` | Sharp edges on the housing and cover | Low | Wear gloves (`SOP-01`) |

## Procedure

Legend — **Sim**: how the step is represented in the VR simulation. **Gate**: a safety gate (must be satisfied before the procedure
continues). **Critical**: skipping or getting it wrong is a critical error in an assessed attempt.

| ID | Step | Expected outcome | Sim | Gate | Critical | Hazards | Tools |
|---|---|---|---|---|---|---|---|
| `SOP-01` | Put on all required PPE. | PPE-01 to PPE-04 worn before touching the unit. | Not simulated (confirm) | ✔ | ✔ | HAZ-02, 03, 05 | — |
| `SOP-02` | Stop the unit, apply lock-out / tag-out and verify zero energy. | Isolation applied and verified; unit cannot start. | Not simulated (confirm) | ✔ | ✔ | HAZ-01 | — |
| `SOP-03` | Wipe dust and debris from around the housing and cover before opening. | No loose debris near the intake opening. | Not simulated (inspect) | | | HAZ-04 | TOOL-03 |
| `SOP-04` | Remove the cover retaining bolt and place it on the parts tray. | Bolt removed and on the tray, not dropped or left on the unit. | **Remove `Bolt`** | | ✔ | HAZ-04 | TOOL-01 |
| `SOP-05` | Remove the filter cover and place it on the parts tray. | Cover off and on the tray. | **Remove `Cover`** | | | HAZ-05 | — |
| `SOP-06` | Lift out the used air filter element and place it on the parts tray. | Element removed without tapping or dropping it. | **Remove `air_filter_atlas_copco_g75_comperesor_v1`** | | ✔ | HAZ-03, 04 | — |
| `SOP-07` | Inspect the housing and intake for debris or damage; wipe the seat. | Housing clean and undamaged. | Not simulated (inspect) | | ✔ | HAZ-04 | TOOL-03 |
| `SOP-08` | Fit the new air filter element, correctly oriented and fully seated. | Element seated flush in the housing. | **Install `air_filter_atlas_copco_g75_comperesor_v1`** | | ✔ | HAZ-04 | — |
| `SOP-09` | Refit the filter cover. | Cover seated on the housing. | **Install `Cover`** | | | HAZ-05 | — |
| `SOP-10` | Refit the retaining bolt and tighten to specification. | Bolt tightened to [SME: torque]. | **Install `Bolt`** | | ✔ | HAZ-04 | TOOL-01, TOOL-02 |
| `SOP-11` | Check that all parts and tools are accounted for, then remove lock-out. | No loose parts or tools; lock-out removed only after this check. | Not simulated (confirm) | ✔ | ✔ | HAZ-01, 04 | — |

**Cautions** (shown on the board for the relevant step): `SOP-04`/`06`/`08`/`10` — *Nothing may be held or set down over the open intake.*
`SOP-06` — *Do not tap or blow out the used element.*

## Learning objectives
| ID | Objective | Steps | Observable behaviours |
|---|---|---|---|
| `LO-1` | Establish a safe working condition before maintenance. | SOP-01, 02, 11 | Confirms PPE before touching the unit; confirms isolation before opening; confirms the final check before lock-out removal. |
| `LO-2` | Remove the filter assembly in the correct order, keeping every part. | SOP-04, 05, 06 | Removes bolt, then cover, then filter; places each removed part on the tray, not on the unit or floor. |
| `LO-3` | Prevent foreign objects reaching the intake. | SOP-03, 06, 07, 11 | Cleans around the housing first; inspects the housing before refitting; completes the parts/tools check. |
| `LO-4` | Reinstall in the reverse order with correct orientation. | SOP-08, 09, 10 | Fits filter, then cover, then bolt; filter seated in the correct orientation. |
| `LO-5` | Fasten to specification. | SOP-10 | Tightens the bolt with the correct tool to the stated torque. |

## Simulation traceability
| SOP step | Simulation step (`Assembly_001`) |
|---|---|
| `SOP-04` | 0 — Remove `Bolt` |
| `SOP-05` | 1 — Remove `Cover` |
| `SOP-06` | 2 — Remove `air_filter_atlas_copco_g75_comperesor_v1` |
| `SOP-08` | 3 — Install `air_filter_atlas_copco_g75_comperesor_v1` |
| `SOP-09` | 4 — Install `Cover` |
| `SOP-10` | 5 — Install `Bolt` |
| `SOP-01`, `02`, `03`, `07`, `11` | not simulated yet — need Confirm / Inspect step actions (see the SDK step-model work) |

## Open questions for the SME
1. Correct PPE list, dust-mask class, and any lock-out specifics for this unit.
2. Cooling time before work may begin.
3. Is the used element discarded or inspected/cleaned? (changes `SOP-06`/`SOP-07`)
4. Bolt size, torque value, and whether a sealing component must be replaced.
5. Which mistakes should be **critical** in assessment (currently: PPE, isolation, bolt retention, element handling, housing inspection, seating, torque, final check).
6. Whether the unit has a filter-restriction indicator that must be reset after replacement.
