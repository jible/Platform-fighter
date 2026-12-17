# Online multiplayer plan

The agreed design and the work left. The rollback core and simulation stay. The lobby, messaging and connection code (`NetworkManager`, `LobbyManager`, the online menus) gets replaced. The old ENet `NetworkManager` is archived in `archive/enet/`.

## Design

### Connection and lobby
- Two separate interfaces:
  - **Connection** moves bytes between machines, reliably or unreliably, and reports who connected or left.
  - **Lobby** covers creating, joining, inviting, who's in it and the match settings.
- No Steam or Godot networking types (Steam IDs, RPCs, Godot dictionaries) above those interfaces.
- In code: `ITransport` (connection), `ILobbyService` (lobby), `NetPeerId` for machines and `LobbyAddress` for join targets, all in `code/net/`.
- Game code goes through `NetSession`, held by the static `Net` (`Net.IsHost`, `Net.Session.SendToHost`, `Net.MessageReceived`). Packets are one `NetMessageType` byte then the payload.
- First version: Steam through Steamworks.NET, tested on app ID 480 until the real one is approved. Direct IP was dropped. A custom server, or platforms such as consoles, come later as new versions of the same interfaces.

### Players
- Online is 1v1 for now, one player per machine, enforced by the online menu. Local play keeps several players on one machine.
- Kept open for 4 players:
  - Each machine sends only its own inputs, straight to every other machine. The host runs the lobby, but has no special role during a match.
  - Nothing assumes there is a single other player. Inputs are labelled by player number.
  - A tick is final only once every player's input for it has arrived.

### Delay settings
| | Online Delay | Extra Delay |
|---|---|---|
| Applies to | Both players | Only this machine |
| Set by | The host, shown to both players | Each player, in advanced settings |
| Saved | With the lobby | Per machine, not per tag |
| Default | 2 ticks | 0 ticks |
| Changes | Between matches only | Between matches only |

- The two together are capped at 10 ticks.
- Inputs are stamped for `input tick + Online Delay`. The simulation runs `Extra Delay` ticks further behind, so that player's controls feel `Online + Extra` ticks late.
- Extra Delay must hold back the simulation. It must not change the input stamps or delay sending, since that would move the cost or the benefit to the opponent.
- Typical rollback is about the connection time minus the total delay. Once the delay covers the connection, more only makes the controls feel slower.
- The first ticks of a match, before any delayed input applies, count as nothing pressed on every machine.
- Each setting gets one plain line of explanation, with the longer one below it. Players need to see their ping or rollbacks to tune it.

### Keeping machines in step
- Matches start together. Whoever is ahead slows down, and a machine waits instead of passing the rollback cap.
- Compare **input** ticks, not simulation ticks. Otherwise a player using Extra Delay looks like they're running behind, and their opponent gets slowed down.

### History sizes
- Input history and saved game states get separate sizes. `TickManager.MaxTicks` sets both today.
- With a rollback cap of 10 ticks, input history needs up to 62 ticks: 31 back (the cap, plus 21 for the input buffer), 30 ahead (the cap, plus both players' delay), and the current one. Use 128.

### Agreed before a match starts
- Characters, stage, lives, Online Delay, and each player's Input Buffer. Input Buffer changes which presses count, so every machine must use the same value for a player. Extra Delay doesn't need sharing.
- Game version and character and stage files, compared by hash. Exported builds prefer copies saved in `user://`, so these can differ between machines.

## Tasks
- [x] Offline rollback test, `code/tests/RollbackTest.tscn`
- [ ] Extend the test to every character
- [x] Connection and lobby interfaces, and `NetSession` in place of `NetworkManager`
- [ ] Input sending: unreliable, with inputs acknowledged and resent until they arrive
- [ ] Split input history from saved states, and add both delays
- [ ] Start matches together, keep machines in step, and cap the rollback. Starting together is done (`code/match/MatchStart.cs`: load handshake, then the host waits half the ping); the rollback cap is done (`InputManager.CanRunTick`, 8 ticks); keeping in step is still to do
- [ ] Desync check that only compares final ticks
- [ ] Match setup agreement
- [ ] Disconnects, match end and rematches
- [ ] Fake lag and packet loss, with two copies of the game on one PC
- [ ] Steam connection and lobby. First version in `code/net/steam/`, not yet tested between two machines. Still to do: joining from the `+connect_lobby` launch argument, invites from the menus

## Problems in the current code
Found by reading it, not by playing online.
- Packets carry the last 5 inputs with nothing acknowledged. Once they're unreliable, a long enough run of lost packets would lose inputs for good.
- The current tick's input isn't in its own packet, so every input is sent a tick late.
- With three or more machines, the host passes on its predictions of other players' inputs as if they were real.
- `GetLatestConfirmedFrame` returns the newest tick received from anyone, so the desync check can compare ticks that aren't final.
- Hashes cover the raw bytes of each struct, including unused padding. If that ever differs between machines, it would report a desync that isn't there.
- Nothing handles a player leaving, and the connection never goes back to disconnected.
- A match can end on a predicted death that a rollback would have undone.
