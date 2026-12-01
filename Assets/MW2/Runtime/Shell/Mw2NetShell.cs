using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// MercNet, the lobby of netshell.dll: NetShellMain2 0x1002c550. Callsign and connection, room list (games.c), ready room, options
    /// and mission (hostopts.c), 'Mech (mechs.c), launch (network.c, shellsim.c) and scores (FUN_1001ad60). Adaptation: drawn with Unity's
    /// IMGUI with the original texts in the look of the shell's Options screens, not the NET* screens of MW2.PRJ; only the TCP/IP connection exists. Start: --mw2-net [--mw2-net-test].
    /// </summary>
    public sealed class Mw2NetShell : MonoBehaviour
    {
        public string GameFolder = Mw2GameFolder.Default;
        public static Mw2NetShell Instance;

        PrjArchive _prj;
        NetMechTable _mechs;
        readonly List<NetMission> _missions = new List<NetMission>();
        NetTransport _net;
        NetLobbySession _session;
        enum Screen { Crosslink, Rooms, Ready, Loading, Battle, Scores }
        Screen _screen = Screen.Crosslink;
        string _callsign = "MechWarrior", _address = "127.0.0.1", _password = "", _chat = "", _roomName = "";
        int _chassis, _variant;
        int _mission;
        byte _hostOptions = 0x3d, _hostTemperature, _hostGravity;
        byte _hostTimeOfDay = 1; // netshell1002d860 default; spinner1000a580: Std(0), Custom(1).
        bool _teamGame;
        GameObject _root;
        string _status = "";
        Vector2 _scroll;

        public IReadOnlyList<NetMission> Missions => _missions;
        public NetLobbySession Session => _session;
        public NetMechTable MechTable => _mechs;
        public Mw2NetGame Game { get; private set; }
        public string LastScores { get; private set; } = "";
        public bool ScoresVisible => _screen == Screen.Scores;
        public byte HostTimeOfDay => _hostTimeOfDay;

        /// <summary>Host options1000a580/1000b6e0: original two-entry time spinner, copied to room+0xb at creation.</summary>
        public void SelectTimeOfDay(byte value)
        {
            if (value > 1) throw new ArgumentOutOfRangeException(nameof(value), "Time spinner contains Std and Custom");
            _hostTimeOfDay = value;
        }

        public static bool Bootstrap()
        {
            var args = Environment.GetCommandLineArgs();
            if (!args.Contains("--mw2-net")) return false;
            var go = new GameObject("MercNet");
            DontDestroyOnLoad(go);
            var shell = go.AddComponent<Mw2NetShell>();
            int folder = Array.IndexOf(args, "--game-folder");
            // A Titanium disc given here means the copy the shell made of it (Mw2DiscInstall).
            if (folder >= 0 && folder + 1 < args.Length) shell.GameFolder = Mw2DiscInstall.Resolve(args[folder + 1]);
            if (args.Contains("--mw2-net-test")) go.AddComponent<Mw2NetSelfTest>();
            return true;
        }

        void Awake()
        {
            Instance = this;
            // Host adaptation: Update/Poll must keep servicing peers when the window loses focus.
            // This belongs to normal MercNet startup, not only to the automated network test.
            Application.runInBackground = true;
        }

        void Start() { LoadData(); }

        /// <summary>FUN_1001c850 and FUN_1001eae0: MISSIONS\*.mwm and the 'Mech table.</summary>
        public void LoadData()
        {
            if (_prj != null) return;
            _prj = new PrjArchive(Path.Combine(GameFolder, "MW2.PRJ"));
            _mechs = new NetMechTable(_prj);
            string folder = Path.Combine(GameFolder, "MISSIONS");
            if (Directory.Exists(folder))
                foreach (var file in Directory.GetFiles(folder, "*.mwm").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var mission = NetMission.Load(file);
                    if (mission != null) _missions.Add(mission);
                }
            _chassis = Math.Max(0, _mechs.Find("commando"));
            Debug.Log($"MercNet: {_missions.Count} missions, {_mechs.Items.Count} 'Mechs");
        }

        public void HostRoom(string callsign, int port, int mission, bool team, int maxPlayers = 8, string password = "", byte options = 0)
        {
            Close();
            _callsign = callsign;
            _net = new NetTransport(callsign, port) { ModSet = Mw2Mods.Catalog.Fingerprint() };
            _net.Host($"{callsign}'s Ready Room", maxPlayers, password);     // "%s's Ready Room"
            _session = new NetLobbySession(_net) { WantMech = (ushort)((_chassis << 7) | _variant) };
            _session.OpenHost(_missions[mission].Prefix, options, team, timeOfDay: _hostTimeOfDay);
            _screen = Screen.Ready;
        }

        public void JoinRoom(string callsign, IPEndPoint host, string password = "")
        {
            Close();
            _callsign = callsign;
            _net = new NetTransport(callsign) { ModSet = Mw2Mods.Catalog.Fingerprint() };
            _net.Join(host, password);
            _session = new NetLobbySession(_net) { WantMech = (ushort)((_chassis << 7) | _variant) };
            _screen = Screen.Ready;
        }

        public void SelectMech(int chassis, int variant)
        {
            _chassis = chassis;
            _variant = variant;
            _session?.SetMech(chassis, variant);
        }

        void Close()
        {
            _net?.Dispose();
            _net = null;
            _session = null;
        }

        void OnDestroy()
        {
            Close();
            _prj?.Dispose();
            if (_black != null) Destroy(_black);
            if (_line != null) Destroy(_line);
        }

        void Update()
        {
            if (_session == null) return;
            if (_screen == Screen.Ready)
            {
                _session.Poll(Time.realtimeSinceStartup);
                if (_net.RefuseReason != null) { _status = _net.RefuseReason; Close(); _screen = Screen.Rooms; return; }
                if (_session.Lost) { _status = _session.LostReason; Close(); _screen = Screen.Rooms; return; }
                if (_session.Launch) { _screen = Screen.Loading; StartCoroutine(Launch()); }
            }
        }

        /// <summary>FUN_1001b7b0: en00star..en07star, then the mission with the sorted room; SimMain continues in Mw2NetGame.</summary>
        IEnumerator Launch()
        {
            yield return null;
            var mission = _missions.FirstOrDefault(m => string.Equals(m.Prefix, _session.Room.Mission, StringComparison.OrdinalIgnoreCase));
            if (mission == null)
            {
                // FUN_100163f0.
                _status = "Sorry, that mission is not available on your machine.";
                Close();
                _screen = Screen.Rooms;
                yield break;
            }
            var room = _session.Room;
            var units = _session.Units(_mechs, _prj);
            var files = NetRoster.Files(units, room.TeamGame, room.Options);
            int me = room.Find(_net.MyId);
            var local = units[me];
            Mission.LooseBwd = name => files.TryGetValue(name, out var roster) ? roster : mission.Bwd(name);
            // Load the selected folder before applying FUN_1001c490's room bytes.
            // Otherwise GameOptions can create a folderless fallback while _loaded is
            // false, then replace it with single-play forced bytes once the director exists.
            Mw2Input.GameFolder = GameFolder;
            Mw2MechCombat.NetGame = true;
            room.ApplyTo(Mw2Options.GameOptions);
            Mw2MissionBuilder.NetOverride = room.ApplyTo;
            // en??star order: a team game has teams 0 and 1, free for all one team for each sorted player.
            Mw2MissionDirector.PlayerTeam = room.TeamGame ? local.Team : me;
            try { _root = Mw2MissionBuilder.Build(_prj, GameFolder, mission.Prefix, local.Model.ToLowerInvariant(), 1, local.Mek); }
            catch (Exception error) { Debug.LogException(error); }
            finally
            {
                Mission.LooseBwd = null;
                Mw2MissionBuilder.NetOverride = null;
            }
            if (_root == null)
            {
                Mw2MechCombat.NetGame = false;
                _status = "The mission could not be loaded.";
                Close();
                _screen = Screen.Rooms;
                yield break;
            }
            // Player index = room index: the same order as the GPS records of the en??star files.
            var sorted = Mw2MechCombat.All
                .Where(c => c.IsPlayer || (c.SourceFile != null && c.SourceFile.StartsWith("en", StringComparison.OrdinalIgnoreCase) && c.SourceFile.EndsWith("star", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(c => c.GamepieceIndex).ToArray();
            if (sorted.Length != room.Players.Count)
                Debug.LogError($"MercNet: {sorted.Length} units for {room.Players.Count} players");
            Game = Mw2NetGame.Begin(_root, _net, room, sorted);
            Mw2Cockpit.MissionLeft = OnMissionLeft;
            _screen = Screen.Battle;
        }

        /// <summary>The end of SimMain: FUN_10022883, then the scores screen (FUN_1001a740).</summary>
        public void OnMissionLeft(bool fled)
        {
            Mw2Cockpit.MissionLeft = null;
            if (Game != null)
            {
                Game.Leave();
                LastScores = ScoresText(Game);
            }
            StartCoroutine(FinishLeaving());
        }

        IEnumerator FinishLeaving()
        {
            // Lets the reliable SS reach the others before dpClose.
            float until = Time.realtimeSinceStartup + 1f;
            while (Time.realtimeSinceStartup < until) { _net?.Poll(Time.realtimeSinceStartup); yield return null; }
            if (_root != null)
            {
                // Build deliberately keeps the player's mech outside the mission root.
                // The original simulation returns before netshell builds its separate scores screen.
                var director = _root.GetComponent<Mw2MissionDirector>();
                if (director != null && director.Player != null && !director.Player.transform.IsChildOf(_root.transform))
                {
                    director.Player.gameObject.SetActive(false);
                    Destroy(director.Player.gameObject);
                }
                _root.SetActive(false);
                Destroy(_root);
            }
            _root = null;
            yield return null; // Complete Unity's deferred destruction before showing results.
            Mw2MissionDirector.PlayerTeam = 0;
            Mw2ImageEnhancement.Enabled = false;
            Mw2Pause.ResetForMissionExit();
            Mw2Options.Reset();
            Game = null;
            Close();
            _screen = Screen.Scores;
        }

        /// <summary>FUN_1001ad60: "%s killed %s %d times." and the winner line.</summary>
        public static string ScoresText(Mw2NetGame game)
        {
            var lines = new List<string>();
            string Name(int i) => game.Net.PlayerName(game.Ids[i]) ?? game.Units[i]?.DisplayName ?? "";
            if (game.WinnerIndex >= 0) lines.Add(Mw2Lang.Format("%s successfully completed the mission!", Name(game.WinnerIndex)));
            else lines.Add(Mw2Lang.Tr("This mission has not yet been completed."));
            for (int killer = 0; killer < game.Ids.Length; killer++)
                for (int victim = 0; victim < game.Ids.Length; victim++)
                {
                    int n = game.Kills[killer, victim];
                    if (killer == victim && n == 0) continue;
                    lines.Add(n == 0 ? Mw2Lang.Format("%s never killed %s.", Name(killer), Name(victim))
                        : n == 1 ? Mw2Lang.Format("%s killed %s once.", Name(killer), Name(victim))
                        : Mw2Lang.Format("%s killed %s %d times.", Name(killer), Name(victim), n));
                }
            for (int i = 0; i < game.Ids.Length; i++) lines.Add($"{Name(i)}: {game.Scores[i]}");
            return string.Join("\n", lines);
        }

        static string T(string text) => Mw2Lang.Tr(text);

        // ---- look: as the shell's Options screens (ControlsScreen, ModsScreen, FolderScreen) ----
        // Black, a red title with a dark shadow, grey text, white options that turn red under the mouse, fields with a grey
        // underline. Drawn in the 4:3 picture of the shell, with the font size taken from its height.

        static readonly Color White = new Color32(236, 236, 236, 255), Red = new Color32(230, 32, 32, 255),
            Grey = new Color32(140, 140, 140, 255), TitleShadow = new Color32(90, 0, 0, 255);
        GUIStyle _title, _titleShadow, _grey, _greyWrap, _white, _redWrap, _option, _optionGrey, _field;
        int _fontSize;
        float _areaWidth;
        Texture2D _black, _line;

        static Texture2D Solid(Texture2D t, Color c)
        {
            if (t != null) return t;
            t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        void Styles(float pictureHeight)
        {
            int size = Mathf.Clamp(Mathf.RoundToInt(pictureHeight / 42f), 12, 30);
            if (_title != null && size == _fontSize) return;
            _fontSize = size;
            _black = Solid(_black, Color.black);
            _line = Solid(_line, Grey);
            GUIStyle Text(Color c, int fontSize, FontStyle style = FontStyle.Normal) => new GUIStyle(GUI.skin.label)
            {
                fontSize = fontSize, fontStyle = style, normal = { textColor = c, background = null },
                hover = { textColor = c }, active = { textColor = c }, padding = new RectOffset(0, 0, 1, 1),
                margin = new RectOffset(0, 0, 0, 0), wordWrap = false
            };
            _title = Text(Red, size * 2, FontStyle.Bold);
            _title.alignment = TextAnchor.MiddleCenter;
            _titleShadow = new GUIStyle(_title) { normal = { textColor = TitleShadow } };
            _grey = Text(Grey, size);
            _greyWrap = new GUIStyle(_grey) { wordWrap = true };
            _white = Text(White, size, FontStyle.Bold);
            _redWrap = Text(Red, size);
            _redWrap.wordWrap = true;
            _option = Text(White, size);
            _option.hover.textColor = Red;
            _option.active.textColor = Red;
            _option.margin = new RectOffset(0, size * 2, 0, 0);
            _optionGrey = new GUIStyle(_option) { normal = { textColor = Grey } };
            _field = new GUIStyle(GUI.skin.textField)
            {
                fontSize = size, border = new RectOffset(0, 0, 0, 0), padding = new RectOffset(2, 2, 2, 3),
                margin = new RectOffset(0, size, 0, 0), clipping = TextClipping.Clip,
            };
            foreach (var st in new[] { _field.normal, _field.hover, _field.focused, _field.active,
                         _field.onNormal, _field.onHover, _field.onFocused, _field.onActive })
            {
                st.background = _black;
                st.textColor = White;
            }
            _field.focused.textColor = Red;
        }

        bool Option(string text, GUIStyle style = null) => GUILayout.Button(text, style ?? _option, GUILayout.ExpandWidth(false));

        void Title(string text)
        {
            var r = GUILayoutUtility.GetRect(new GUIContent(text), _title, GUILayout.ExpandWidth(true));
            float shadow = Mathf.Max(2f, _fontSize / 8f);
            GUI.Label(new Rect(r.x + shadow, r.y + shadow, r.width, r.height), text, _titleShadow);
            GUI.Label(r, text, _title);
            GUILayout.Space(_fontSize * 0.5f);
        }

        string Field(string value, int maxLength, float width)
        {
            var w = GUILayout.Width(width);
            value = maxLength > 0 ? GUILayout.TextField(value ?? "", maxLength, _field, w) : GUILayout.TextField(value ?? "", _field, w);
            var r = GUILayoutUtility.GetLastRect();
            if (Event.current.type == EventType.Repaint) GUI.DrawTexture(new Rect(r.x, r.yMax, r.width, 1), _line);
            return value;
        }

        void Status()
        {
            if (!string.IsNullOrEmpty(_status)) GUILayout.Label(T(_status), _redWrap);
        }

        void Gap(float lines = 0.5f) => GUILayout.Space(_fontSize * lines);

        void OnGUI()
        {
            if (_screen == Screen.Battle) return;
            float sw = UnityEngine.Screen.width, sh = UnityEngine.Screen.height;
            float h = Mathf.Min(sh, sw * 0.75f), w = h / 0.75f;
            var picture = new Rect((sw - w) * 0.5f, (sh - h) * 0.5f, w, h);
            Styles(picture.height);
            GUI.matrix = Matrix4x4.identity;
            GUI.color = Color.white;
            // Scores are a separate netshell page, not an overlay on the cockpit; every page is drawn on black.
            if (Event.current.type == EventType.Repaint) GUI.DrawTexture(new Rect(0, 0, sw, sh), _black);
            var area = new Rect(picture.x + picture.width * 0.03f, picture.y + picture.height * 0.02f,
                                picture.width * 0.94f, picture.height * 0.96f);
            _areaWidth = area.width;
            GUILayout.BeginArea(area);
            switch (_screen)
            {
                case Screen.Crosslink: DrawCrosslink(); break;
                case Screen.Rooms: DrawRooms(); break;
                case Screen.Ready: DrawReady(); break;
                case Screen.Loading:
                    Title("MERCNET");
                    GUILayout.Label(T("Waiting for remote players..."), _white);
                    break;
                case Screen.Scores: DrawScores(); break;
            }
            GUILayout.EndArea();
        }

        void DrawCrosslink()
        {
            Title(T(" Establish System Crosslink").Trim());
            GUILayout.Label(T(" Enter Your Callsign").Trim(), _white);
            _callsign = Field(_callsign, 0x14, _areaWidth * 0.5f);
            Gap();
            if (Option(T("Select")))
            {
                // FUN_10003ca0.
                if (string.IsNullOrWhiteSpace(_callsign)) _status = "You must enter a callsign!";
                else { _status = ""; _screen = Screen.Rooms; }
            }
            Gap();
            Status();
        }

        void DrawRooms()
        {
            Title(T("Pilot's Lounge"));
            Status();
            GUILayout.Label(T("This is the server's IP address field."), _grey);
            _address = Field(_address, 0, _areaWidth * 0.5f);
            Gap(0.3f);
            GUILayout.Label(T("Input Password"), _grey);
            _password = Field(_password, 0, _areaWidth * 0.5f);
            Gap();
            if (Option(T("Join the currently selected room.")))
            {
                if (IPAddress.TryParse(_address, out var ip)) JoinRoom(_callsign, new IPEndPoint(ip, NetTransport.DefaultPort), _password);
                else _status = "You must first specify a machine to connect to.";
            }
            Gap(1.5f);
            _mission = Mathf.Clamp(_mission, 0, Mathf.Max(0, _missions.Count - 1));
            GUILayout.Label(_missions.Count > 0 ? Mw2Lang.Format("Mission: %s (%s)", _missions[_mission].Name, _missions[_mission].Prefix) : T("No missions"), _white);
            if (_missions.Count > 0) _teamGame = _missions[_mission].Modes[0].Team != 0;
            GUILayout.Label(T(_teamGame ? "Team Missions" : "Free for all"), _grey);
            Gap(0.3f);
            GUILayout.BeginHorizontal();
            if (Option(T("Click to choose previous available mission."))) _mission = (_mission + _missions.Count - 1) % Math.Max(1, _missions.Count);
            if (Option(T("Click to choose next available mission."))) _mission = (_mission + 1) % Math.Max(1, _missions.Count);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            Gap();
            // FUN_1001c490: the host's choices (the screens of hostopts.c). A switch is white when on, grey when off.
            void Switch(byte bit, string text)
            {
                bool on = (_hostOptions & bit) != 0;
                if (Option(T(text) + ": " + T(on ? "ON" : "OFF"), on ? _option : _optionGrey))
                    _hostOptions = (byte)(on ? _hostOptions & ~bit : _hostOptions | bit);
            }
            GUILayout.BeginHorizontal();
            Switch(1, "Regenerate");
            Switch(4, "Heat");
            Switch(0x10, "Collision damage");
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            Switch(8, "Splash damage");
            Switch(0x20, "Radar");
            Switch(2, "Unlimited ammo");
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Option(Mw2Lang.Format("Air temperature: %s", T(new[] { "mission", "-50", "10", "70" }[_hostTemperature])))) _hostTemperature = (byte)((_hostTemperature + 1) % 4);
            if (Option(Mw2Lang.Format("Gravity: %s", _hostGravity == 0 ? T("mission") : (_hostGravity / 16f).ToString("0.00") + " G"))) _hostGravity = (byte)((_hostGravity + 8) % 40);
            if (Option(Mw2Lang.Format("Time: %s", T(_hostTimeOfDay == 0 ? "Std" : "Custom")))) SelectTimeOfDay((byte)(_hostTimeOfDay ^ 1));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            Gap();
            if (_missions.Count > 0 && Option(T("Host a game.")))
            {
                HostRoom(_callsign, NetTransport.DefaultPort, _mission, _teamGame, _missions[_mission].Modes[0].MaxPlayers, _password, _hostOptions);
                _session.Room.Temperature = _hostTemperature;
                _session.Room.Gravity = _hostGravity;
            }
        }

        void DrawReady()
        {
            if (_session == null) return;
            Title(_net.MyId == NetTransport.NoId ? T("Connecting...") : _net.SessionName);
            var room = _session.Room;
            var mission = _missions.FirstOrDefault(m => string.Equals(m.Prefix, room.Mission, StringComparison.OrdinalIgnoreCase));
            GUILayout.Label(Mw2Lang.Format("Mission: %s  %s", mission != null ? mission.Name : room.Mission, T(room.TeamGame ? "Team Missions" : "Free for all")), _white);
            Gap(0.3f);
            foreach (var p in room.Players)
            {
                string mech = p.Chassis < _mechs.Items.Count ? NetMechTable.Mek(_mechs.Items[p.Chassis].Code, p.Variant) : "?";
                bool isReady = (p.Flags & NetRoom.FlagReady) != 0;
                GUILayout.Label($"{_net.PlayerName(p.Id)}  {mech}  {(room.TeamGame ? Mw2Lang.Format("Team %s", (char)('A' + p.Team)) : "")}  {(isReady ? T("Ready") : "")}",
                                isReady ? _white : _grey);
            }
            Gap();
            var chassis = _mechs.Items[Mathf.Clamp(_chassis, 0, _mechs.Items.Count - 1)];
            GUILayout.Label(Mw2Lang.Format("'Mech: %s (%d T)  %s", chassis.Name, chassis.Tons, NetMechTable.Mek(chassis.Code, _variant)), _white);
            Gap(0.3f);
            GUILayout.BeginHorizontal();
            if (Option(T("Click here to go to the previous 'Mech chassis."))) { int c = (_chassis + _mechs.Items.Count - 1) % _mechs.Items.Count; SelectMech(c, FirstVariant(c)); }
            if (Option(T("Click here to go to the next 'Mech chassis."))) { int c = (_chassis + 1) % _mechs.Items.Count; SelectMech(c, FirstVariant(c)); }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (Option(T("next configuration"))) { var v = chassis.Variants; if (v.Count > 0) SelectMech(_chassis, v[(v.IndexOf(_variant) + 1) % v.Count]); }
            int me = room.Find(_net.MyId);
            if (me >= 0)
            {
                bool ready = (room.Players[me].Flags & NetRoom.FlagReady) != 0;
                if (room.TeamGame && Option(T("Click here to change your clan allegiance"))) _session.SetTeam(room.Players[me].Team ^ 1);
                Gap();
                if (Option(T(ready ? "Launch (waiting)" : "Click here when you are ready to launch."), ready ? _optionGrey : _option)) _session.SetReady(!ready);
            }
            Gap();
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, GUILayout.ExpandHeight(true));
            foreach (var line in _session.ChatLines) GUILayout.Label(line, _greyWrap);
            GUILayout.EndScrollView();
            Gap(0.3f);
            GUILayout.BeginHorizontal();
            string send = T("Send");
            float sendWidth = _option.CalcSize(new GUIContent(send)).x + _option.margin.right;
            _chat = Field(_chat, 0x4f, _areaWidth - sendWidth - _fontSize * 2);
            GUILayout.Space(_fontSize);
            if (Option(send) && _chat.Length > 0) { _session.Chat(_chat); _chat = ""; }
            GUILayout.EndHorizontal();
            Gap();
            GUILayout.BeginHorizontal();
            if (Option(T("Close connection and restart."))) { Close(); _screen = Screen.Rooms; }
            // FUN_10018e00.
            if (Option(T("Click here to exit MercNet."))) Application.Quit();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        int FirstVariant(int chassis)
        {
            var v = _mechs.Items[chassis].Variants;
            return v.Count > 0 ? v[0] : 0;
        }

        void DrawScores()
        {
            Title("MERCNET");
            GUILayout.Label(LastScores, _greyWrap);
            Gap();
            if (Option(T("Leave"))) _screen = Screen.Rooms;
        }
    }
}
