using PropHunt.Hunt;
using UnityEngine;

namespace PropHunt.Ui
{
    /// <summary>
    /// IMGUI HUD of Prop Hunt: role menu, phase, timer, hiders left, health,
    /// disguise status (as a hider), black screen (as the hunter during the hiding phase) and end screen.
    /// </summary>
    public class PropHuntHUD : MonoBehaviour
    {
        public PropHuntGameManager game;

        GUIStyle _panel, _big, _title, _small, _button;

        void InitStyles()
        {
            if (_panel != null) return;
            _panel = new GUIStyle(GUI.skin.box) { fontSize = 16, alignment = TextAnchor.MiddleCenter, richText = true };
            _big = new GUIStyle(GUI.skin.label) { fontSize = 30, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, richText = true, wordWrap = true };
            _title = new GUIStyle(_big) { fontSize = 52 };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter, richText = true, wordWrap = true };
            _button = new GUIStyle(GUI.skin.button) { fontSize = 18, richText = true, wordWrap = true, alignment = TextAnchor.MiddleCenter };
        }

        void OnGUI()
        {
            if (game == null) game = PropHuntGameManager.Instance;
            if (game == null) return;
            InitStyles();
            GUI.depth = -10; // above the debug HUD

            switch (game.Phase)
            {
                case RoundPhase.ChoosingRole: DrawRoleMenu(); break;
                case RoundPhase.Hiding: DrawHiding(); break;
                case RoundPhase.Hunting: DrawTopPanel(); DrawHunting(); break;
                case RoundPhase.Over: DrawTopPanel(); DrawEnd(); break;
            }
        }

        // ------------------------------------------------------------------ screens

        void DrawRoleMenu()
        {
            float w = Screen.width, h = Screen.height;
            Fill(new Rect(0, 0, w, h), new Color(0.05f, 0.06f, 0.09f, 0.92f));
            GUI.Label(new Rect(0, h * 0.14f, w, 70), "PROP HUNT", _title);
            GUI.Label(new Rect(0, h * 0.14f + 70, w, 30), "Choisis ton rôle", _small);

            float bw = 320, bh = 170, gap = 40, y = h * 0.38f;
            float x = (w - bw * 2 - gap) / 2f;
            if (GUI.Button(new Rect(x, y, bw, bh),
                    "<size=26><b>CHASSEUR</b></size>\n\nTrouve et élimine les props cachés.\nAttention : tirer sur un vrai objet coûte de la vie.\n\n<color=#bbbbbb>[1] ou [X]</color>", _button))
                game.ChooseRole(PlayerRole.Hunter);
            if (GUI.Button(new Rect(x + bw + gap, y, bw, bh),
                    "<size=26><b>CACHÉ</b></size>\n\nReste immobile pour te transformer en objet et échappe au chasseur.\n\n<color=#bbbbbb>[2] ou [Y]</color>", _button))
                game.ChooseRole(PlayerRole.Hider);
        }

        void DrawHiding()
        {
            float w = Screen.width, h = Screen.height;
            int t = Mathf.CeilToInt(game.TimeLeft);
            if (game.PlayerIsHunter)
            {
                // Blindfold: the hunter cannot see where the props go
                Fill(new Rect(0, 0, w, h), new Color(0f, 0f, 0f, 0.97f));
                GUI.Label(new Rect(0, h * 0.4f, w, 50), "Les props se cachent...", _big);
                GUI.Label(new Rect(0, h * 0.4f + 50, w, 30), $"La chasse commence dans {t} s", _small);
                return;
            }

            Fill(new Rect(0, 50, w, 80), new Color(0f, 0f, 0f, 0.5f));
            GUI.Label(new Rect(0, 55, w, 40), $"Cache-toi ! Le chasseur arrive dans {t} s", _big);
            GUI.Label(new Rect(0, 95, w, 30), "Reste immobile pour te transformer en objet", _small);
            DrawDisguiseStatus();
        }

        void DrawTopPanel()
        {
            float w = Screen.width;
            string phase = game.Phase == RoundPhase.Hunting ? "CHASSE" : "FIN DE MANCHE";
            string health;
            if (game.PlayerIsHunter)
                health = $"Vie : <b>{HunterHealth()}</b>";
            else
            {
                var me = game.playerHider;
                health = $"Ta vie : <b>{(me != null ? me.Health : 0):0}</b>   |   Chasseur : <b>{HunterHealth()}</b> PV";
            }
            string text = $"<b>{phase}</b>   Temps {FormatTime(game.TimeLeft)}   |   Props : <b>{game.HidersAlive}/{game.HidersTotal}</b>   |   {health}";
            GUI.Box(new Rect(w / 2f - 330, 10, 660, 34), text, _panel);
        }

        void DrawHunting()
        {
            float w = Screen.width, h = Screen.height;
            if (game.PlayerIsHunter)
                GUI.Label(new Rect(0, h - 60, w, 24), "[Clic gauche / RT] Tirer   -   attention : tirer sur un vrai objet coûte de la vie", _small);
            else
                DrawDisguiseStatus();
        }

        void DrawDisguiseStatus()
        {
            var disguise = game.playerHider != null ? game.playerHider.Disguise : null;
            if (disguise == null) return;
            float w = Screen.width, h = Screen.height;
            Rect r = new Rect(w / 2f - 200, h - 110, 400, 50);

            if (disguise.IsDisguised)
            {
                string name = disguise.CurrentProp != null ? disguise.CurrentProp.displayName : "objet";
                GUI.Box(r, $"Tu es : <b>{name}</b>  -  ne bouge plus !", _panel);
                var input = game.playerInput;
                if (input != null)
                {
                    bool pad = input.CurrentDevice == "Gamepad";
                    string key = input.GetBindingLabel(input.ChangePropAction, pad);
                    GUI.Label(new Rect(r.x, r.yMax + 4, r.width, 24), $"[{key}] Changer d'objet", _small);
                }
                return;
            }

            GUI.Box(r, "", _panel);
            Rect bar = new Rect(r.x + 10, r.y + 30, r.width - 20, 10);
            Fill(bar, new Color(0f, 0f, 0f, 0.6f));
            Fill(new Rect(bar.x, bar.y, bar.width * disguise.IdleProgress, bar.height), new Color(0.4f, 0.9f, 0.4f, 0.9f));
            GUI.Label(new Rect(r.x, r.y + 4, r.width, 24), "Reste immobile pour te transformer...", _small);
        }

        void DrawEnd()
        {
            float w = Screen.width, h = Screen.height;
            float y = h * 0.33f;
            Fill(new Rect(0, y, w, 190), new Color(0f, 0f, 0f, 0.65f));
            string color = game.PlayerWon ? "#7CFC7C" : "#FF7070";
            string title = game.PlayerWon ? "VICTOIRE" : "DÉFAITE";
            GUI.Label(new Rect(0, y + 10, w, 50), $"<color={color}>{title}</color>", _big);
            GUI.Label(new Rect(0, y + 60, w, 30), game.ResultMessage, _small);

            float bw = 230, gap = 30, bx = (w - bw * 2 - gap) / 2f;
            if (GUI.Button(new Rect(bx, y + 115, bw, 50), "Rejouer  <color=#bbbbbb>[E]</color>", _button)) game.Replay();
            if (GUI.Button(new Rect(bx + bw + gap, y + 115, bw, 50), "Changer de rôle  <color=#bbbbbb>[R]</color>", _button)) game.OpenRoleMenu();
        }

        // ------------------------------------------------------------------ helpers

        string HunterHealth() => game.ActiveHunter != null ? game.ActiveHunter.Health.ToString("0") : "-";

        static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        static string FormatTime(float t)
        {
            int s = Mathf.Max(0, Mathf.CeilToInt(t));
            return $"{s / 60}:{s % 60:00}";
        }
    }
}
