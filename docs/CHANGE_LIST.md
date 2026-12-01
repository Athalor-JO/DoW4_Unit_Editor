# Change list reference

A profile is a plain-text file. One change per line, `#` starts a comment:

```text
<target>   <field>   = <value>
build <unit>  <field>  = <value>
```

The editor writes these lines for you when you double-click values. You can also edit the list
directly (Profile → Edit change list, Ctrl+E) or keep it in any text editor.

## Values

| Value | Meaning |
|---|---|
| `15` | set to 15 |
| `x1.5` | multiply by 1.5 |
| `+20` / `-20` | add / subtract |
| `10%` | 0.10 (for fractions: invulnerable save, veterancy bonuses, reinforcement cost) |
| `0,0,1,1,1,2,2,2,3,3` | one value per veterancy level (veterancy effects only) |

Relative values (`x…`, `+…`) are applied to the campaign base value and the skirmish override
**separately**, each from its own value.

## Targets

Targets are the game's identifiers. `*` and `?` are wildcards (`unit_ork_*_default`). A wildcard
line skips objects that do not have the field. Unit identifiers end in `_default` (playable in
skirmish), `_base` (template, changing it has no effect), `_tls` (Last Stand) or a campaign name.
The editor shows every identifier in the detail view.

| Prefix | Object | Fields |
|---|---|---|
| `unit_` | unit / squad | `squad`, `armor`, `invuln`, `vision`, `range`, `melee_range`, `upkeep`, `retreat_speed`, `retreat_time` |
| `md_` | infantry model | `health`, `speed`, `aoc` (Armour of Contempt) |
| `vehicle_` | vehicle, walker, mounted hero | `health`, `speed` |
| `wpn_` | weapon | `damage`, `blast`, `ap`, `range`, `max_range`, `cooldown` |
| `bdg_` | building | `health`, `armor` |
| `con_` | building construction | `cost`, `req`, `power`, `dominion`, … |
| `res_` | research | `cost`, `time`, `startlevel` (veterancy start level), `noosphere_level` |
| `upg_` | upgrade / wargear | `cost`, `time` |
| `abi_*_reinforcement*` | reinforcement ability (shared by many units) | `spawn_interval` (seconds per model), `reinforce_cost` (share of the model cost), `aid` (heal / repair amount), `aid_period` |
| `vet_` | veterancy | see below |
| `build <unit>` | the unit in every building that builds it | `cost`, `req`, `power`, `waaagh`, `dominion`, `time` |

`cost` alone means the first resource of the list; name the resource to change a specific one.
WAAAGH! is an unlock threshold (the unit needs that much WAAAGH!, it is not spent).

Any other field name is taken as a path inside the object (expert use), e.g.
`unit_spm_intercessor_boltrifle_default  SimulationData.VisionRange = 60`.

## Veterancy (`vet_…`)

| Line | Effect |
|---|---|
| `vet_x  xp = x1.5` | XP needed for every level |
| `vet_x  DMG/level = 10%` | change an existing bonus (name as shown in the editor) |
| `vet_x  +DMG/level = 5%` | add a bonus (or set it if the unit already has it): level n gets n × 5 % |
| `vet_x  +ARMOR/level = 0,0,1,1,1,2,2,2,3,3` | one value per level |
| `vet_x  -DMG/level = 0` | remove a bonus |
| `vet_x  levels = 12` | number of levels; new levels continue the last step (icon above 10 stays blank) |
| `vet_x  levels_xp = 1.2` | each level above the original 10 needs 1.2 × the XP of the previous one |
| `vet_x  models_per_level = 1` | the squad gains models on every level-up (they spawn at once, reinforce as normal) |

Bonus effects: `DMG`, `HP`, `ARMOR`, `AP`, `INVULN`, `FIRERATE`, `ACCURACY`, `RANGE`, `VISION`,
`SPEED`, `COOLDOWN`, `DMGTAKEN`, `HEALING`. Percent effects are relative (`5%` = +5 %), `ARMOR`, `AP`
and `INVULN` are flat values.

Ork, Necron and AdMech units have a separate skirmish veterancy file (`vet_…_skirmish`); the
editor always shows the one used in skirmish.

## Faction-wide groups

```text
group:<faction>:<category>   <field>   = <value>
```

`<faction>` is `spm`, `ork`, `nec`, `adm`, `imp` or `all`. The change is applied to **every variant**
(skirmish, campaign, Last Stand, templates), each relative to its own value.

| Category | Fields |
|---|---|
| `infantry` | `health`, `damage`, `armor`, `speed`, `cost`, `time`, `upkeep`, `range`, `reinforce_time`, `reinforce_cost` |
| `vehicles` | `health`, `damage`, `armor`, `speed`, `cost`, `time`, `upkeep`, `range`, `repair` |
| `heroes` | `health`, `damage`, `armor`, `speed`, `cost`, `time`, `upkeep`, `range` |
| `buildings` | `health`, `armor`, `cost` |
| `general` | `research_cost`, `research_time`, `xp` |

Infantry, vehicles and heroes also accept the veterancy lines (`+DMG/level`, `levels`,
`levels_xp`, `models_per_level`) for all veterancy files of the group. Heroes are units with
`uniq` in their identifier or a hero reinforcement ability (mounted or not). Reinforcement
abilities shared between factions are left out of faction-wide changes.

## Examples

```text
# bigger, cheaper Boyz
unit_ork_choppaboy_choppa_default        squad = 15
build unit_ork_choppaboy_choppa_default  req   = x0.9

# all weapons of AdMech infantry +10 %
group:adm:infantry                       damage = x1.1

# Space Marines reinforce twice as fast
group:spm:infantry                       reinforce_time = x0.5

# every faction: 12 veterancy levels, steep XP curve, +1 model per level for infantry
group:all:infantry                       levels = 12
group:all:infantry                       levels_xp = 1.25
group:all:infantry                       models_per_level = 1
```
