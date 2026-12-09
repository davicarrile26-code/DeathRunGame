# Local profile and LAN multiplayer

## Local profile

- On first launch, create a nickname and password.
- The profile is stored on that device using Unity PlayerPrefs.
- The password is stored as a PBKDF2-HMAC-SHA256 hash with a random salt; the raw password is not stored or sent to other players.
- The local profile is not an online account and does not automatically transfer to another phone.

## LAN rooms

- All players must be connected to the same local Wi-Fi/LAN.
- One player opens the LAN button and selects **Criar sala (Host)**.
- Other players select **Procurar salas na rede** or enter the host's local IPv4 address manually.
- TCP gameplay connection: port 26791.
- UDP room discovery: port 26792.
- The host controls scene changes: when the host opens a level, connected clients load the same scene.

## Current multiplayer scope

This first LAN layer synchronizes player position and rotation and displays remote player avatars. It does not yet make all gameplay authoritative over the network: trap activation, coins, timers, checkpoint/death state, shop purchases and score events still need dedicated network replication and playtesting on real Android devices.

Automatic UDP discovery can be blocked by some routers or Android network settings. Manual IP entry is included as a fallback.
