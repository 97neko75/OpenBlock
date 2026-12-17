using OpenBlock.Mods;
using Silk.NET.Input;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private const int CommandRows = 6;
    private readonly List<string> _history = new();
    private string _input = "", _response = "", _draft = "";
    private bool _consoleOpen;
    private int _historyIndex, _commandPage;

    private void StartCommand()
    {
        CancelActions();
        _input = _draft = _response = "";
        _consoleOpen = true;
        _historyIndex = _history.Count;
        _commandPage = 0;
        _hasMousePosition = false;
        Notify(null);
    }

    private void CommandKey(Key key)
    {
        if (key == Key.Escape)
        {
            _consoleOpen = false;
            _wasFlightTogglePressed = _keyboard.IsKeyPressed(Key.F);
            _hasMousePosition = false;
            UpdateOverlayVertices();
            return;
        }
        var matches = Suggestions();
        if (key == Key.PageUp || key == Key.PageDown)
        {
            _commandPage = Math.Clamp(_commandPage + (key == Key.PageUp ? -1 : 1),0,Math.Max(0,(matches.Length-1)/CommandRows));
            UpdateOverlayVertices();
            return;
        }
        if (key == Key.Enter || key == Key.KeypadEnter)
        {
            var line = _input.Trim();
            if (line.Length == 0) return;
            bool creative=_world.Simulation.State.Creative;
            _response = _mods.Execute(line);
            if (creative!=_world.Simulation.State.Creative) _lastBatch=null;
            if (_isFlying && _world.Simulation.State.Survival)
            {
                _isFlying=false;
                _movement.Reset();
                MoveOutOfSolidBlocks();
            }
            FlushMods();
            if (_history.Count == 0 || _history[^1] != line) _history.Add(line);
            if (_history.Count > 32) _history.RemoveAt(0);
            _historyIndex = _history.Count;
            _input = _draft = "";
        }
        else if (key is Key.Up or Key.Down)
        {
            if (_historyIndex == _history.Count) _draft = _input;
            _historyIndex = Math.Clamp(_historyIndex + (key == Key.Up ? -1 : 1),0,_history.Count);
            _input = _historyIndex == _history.Count ? _draft : _history[_historyIndex];
        }
        else if (key == Key.Tab && matches.Length > 0 && !_input.Contains(' '))
            _input = matches[Math.Min(_commandPage * CommandRows,matches.Length-1)].Name + " ";
        else if (key == Key.Backspace && _input.Length > 0) _input = _input[..^1];
        else if (_input.Length < 56)
        {
            char letter = key switch
            {
                >= Key.A and <= Key.Z => (char)('a' + (key-Key.A)),
                >= Key.Number0 and <= Key.Number9 => (char)('0' + (key-Key.Number0)),
                >= Key.Keypad0 and <= Key.Keypad9 => (char)('0' + (key-Key.Keypad0)),
                Key.Minus => ShiftDown ? '_' : '-',
                Key.Period => '.',
                Key.Space when _input.Length > 0 && _input[^1]!=' ' => ' ',
                _ => '\0'
            };
            if (letter != '\0') _input += letter;
        }
        _commandPage = 0;
        UpdateOverlayVertices();
    }

    private ModLoader.Command[] Suggestions()
    {
        int space = _input.IndexOf(' ');
        return _mods.Commands.Where(c => space < 0 ? c.Name.StartsWith(_input,StringComparison.OrdinalIgnoreCase)
            : c.Name.Equals(_input[..space],StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private void DrawCommands()
    {
        var list = Suggestions();
        int pages = Math.Max(1,(list.Length+CommandRows-1)/CommandRows);
        _commandPage = Math.Min(_commandPage,pages-1);
        Box(0,0,1280,720,Deep,.5f);
        Tile(new(142,100,996,536),Deep,.6f,18);
        Tile(new(142,90,996,536),Ink,.99f,18);
        Tile(new(174,118,46,42),Active);
        Label(">",190,128,Mint,3);
        Label("COMMANDS",240,128,Paper,3);
        Label($"MODS  {_mods.ActiveCount}     PAGE  {_commandPage+1}/{pages}",800,132,Muted);
        Tile(new(174,183,932,52),Deep);
        Label("/"+_input,192,201,Mint);
        Box(205+_input.Length*12,200,3,17,Paper);
        for (int i = 0; i < CommandRows; i++)
        {
            int index = _commandPage * CommandRows+i;
            if (index >= list.Length) break;
            var cmd = list[index];
            int y = 249+i*38;
            if (i == 0) Tile(new(174,y,932,34),Active,.83f);
            Label("/"+cmd.Name,190,y+10,i == 0 ? Mint : Paper);
            Label(cmd.Help,440,y+10,Muted);
            Label(cmd.Owner == null ? "CORE" : "MOD",1030,y+10,cmd.Owner == null ? Muted : Amber);
        }
        if (list.Length == 0) Label("NO MATCH / BACKSPACE TO EDIT",191,260,Amber);
        Box(174,490,932,2,Steel);
        Label(_response.Length > 0 ? _response : "ENTER TO RUN   UP / DOWN FOR HISTORY",181,518,Amber);
        Label("TAB  COMPLETE",180,580,Mint);
        Label("PAGE UP / DOWN  BROWSE",431,580,Muted);
        Label("ESC  RETURN",964,580,Paper);
    }

    private void DrawObjectives()
    {
        int row = 0;
        foreach (var h in _mods.Active)
        {
            if (h.Objective is not { } goal) continue;
            int y = 78 + row*62;
            int w = Math.Max(220,goal.Text.Length*12+34);
            int x = 1258-w;
            Tile(new(x,y,w,52),Ink,.90f,8);
            Label(goal.Text,x+16,y+11,Paper);
            Box(x+16,y+35,w-32,4,Steel);
            if (goal.Goal > 0) Box(x+16,y+35,(int)((w-32)*Math.Min(1d,goal.Current/(double)goal.Goal)),4,Mint);
            if (++row == 3) break;
        }
    }
}
