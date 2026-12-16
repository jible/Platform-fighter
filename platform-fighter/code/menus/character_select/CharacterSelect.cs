using Godot;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization.Metadata;

public partial class CharacterSelect : Control
{
    [Export] Label MessageHolder;
    [Export] VBoxContainer CharacterLabels;
    public Dictionary <int, Label> Labels = [];
    private string PlayScenePath = "uid://t16aulelxjm1";
    private CharSelectMenuState offlineState, hostState, clientState;
    // Checked each time, so leaving the lobby mid-select drops back to offline behaviour
    private CharSelectMenuState CurrentState => Net.IsHost ? hostState : Net.IsClient ? clientState : offlineState;

    public override void _Ready()
    {
        offlineState = new OfflineMenuState(this);
        hostState = new HostMenuState(this);
        clientState = new ClientMenuState(this);

        CurrentState.Ready();

        PopulateUI();
        
        MessageHolder.Text = "Press R to ready";
        PlayerManager.GlobalInstance.PlayerAdded += OnPlayerAdded;
        PlayerManager.GlobalInstance.PlayerRemoved += OnPlayerRemoved;
        Net.MessageReceived += OnNetMessage;
    }

    public override void _ExitTree()
    {
        PlayerManager.GlobalInstance.PlayerAdded -= OnPlayerAdded;
        PlayerManager.GlobalInstance.PlayerRemoved -= OnPlayerRemoved;
        Net.MessageReceived -= OnNetMessage;
    }

    private void OnNetMessage(NetMessageType type, NetPeerId sender, ReadOnlySpan<byte> payload)
    {
        CurrentState.OnNetworkMessageReceived(type, sender, payload);
    }

    public void PopulateUI()
    {
        foreach (var player in PlayerManager.GlobalInstance.AllPlayers)
        {
            if (player == null) continue;
            OnPlayerAdded(player.PlayerNumber);
        }
    }

    public override void _Input(InputEvent @event )
    {
        CurrentState.HandleInput(@event);

    }

    public void GoToPlayScene()
    {
        GetTree().ChangeSceneToFile(PlayScenePath);
    }


    public void OnPlayerAdded(int PlayerNumber)
    {
        GD.Print("playerAdded", PlayerNumber);

        CurrentState.OnPlayerAdded(PlayerNumber);

        Label NewLabel = new();
        CharacterLabels.AddChild(NewLabel);
        Labels[PlayerNumber ] = NewLabel;
        NewLabel.Text = PlayerNumber.ToString();
    }

    public void OnPlayerRemoved(int PlayerNumber)
    {
        GD.Print("playerRemoved");
        Label ToRemove = Labels[PlayerNumber];
        if (ToRemove == null) return;
        Labels.Remove(PlayerNumber);
        ToRemove.QueueFree();
    }

    
    
}



    

    


 

