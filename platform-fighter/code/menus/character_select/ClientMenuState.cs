using Godot;
using System;
using System.Collections.Generic;

public class ClientMenuState: CharSelectMenuState
    {
        public ClientMenuState(CharacterSelect _charSelectScene) : base(_charSelectScene)
        {
        }

        // List of controllers that are waiting to be added as a player

        public override void HandleInput(InputEvent inputEvent)
        {
            if (!inputEvent.IsPressed()) return;
            // Will be negative 1 if no player is bound to it
            int PlayerNumber = PlayerManager.GlobalInstance.GetPlayerNumberFromInput(inputEvent);
            // if (PlayerManager.GlobalInstance.pla) // Try to check if locally there are already too many acvite playter before requesting
            if (inputEvent.IsActionPressed("debug_ready") && PlayerNumber == -1 && !CheckIfQueued(inputEvent))
            {
                PlayerManager.GlobalInstance.QueueController(inputEvent);
                Net.Session.SendToHost(NetMessageType.RequestAddPlayer);

            }
        }

        public bool CheckIfQueued(InputEvent inputEvent)
        {
            foreach (var q in PlayerManager.GlobalInstance.QueuedControllers)
            {
                if (PlayerManager.IsSameDevice(q, inputEvent)) return true;
            }
            return false;
        }

        public override void Ready()
        {
            base.Ready();
        }

        public override void OnNetworkMessageReceived(NetMessageType messageType, NetPeerId sender, ReadOnlySpan<byte> payload)
        {
            if (messageType == NetMessageType.EnterMatch)
            {
                // RollbackManager.GloablInstance.JoinRollback();
                charSelectScene.GoToPlayScene();
            }
        }

    }