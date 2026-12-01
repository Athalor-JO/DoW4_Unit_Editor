# Roadmap

Ideas after 1.0, roughly by value:

* **Veterancy icons above level 10** – find the level sprites in the UI bundles and reuse the
  level-10 icon for higher levels.
* **Extra models only at chosen levels** – wrap the "add model" action in the game's own
  `ConditionalActionConfigData` with a `HasVeterancyLevelConditonData` (e.g. +1 model at 3, 6, 9).
* **WAAAGH! / Noosphere thresholds** – show and edit the unlock thresholds and the WAAAGH! stages
  (18 / 40 / 70) that switch on Ork barracks buffs.
* **Reinforcement as a veterancy bonus** – `SpawnIntervalBuffComponentData` exists in the game.
* **Tests in CI** with a small synthetic data set.
* Python tools: support `group:` lines and veterancy effects, or retire them.
