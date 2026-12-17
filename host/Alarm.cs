/*
 * 짱디터 알림 (알람)
 *
 * 에디터와는 따로 도는 기능이다.
 * 정해 둔 때가 되면 화면 오른쪽 아래에 창을 띄워 알려 준다.
 * 짱디터가 트레이에 숨어 있어도 호스트의 타이머는 계속 돌기 때문에 울린다.
 */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace JJ
{
    /// <summary>알림 하나</summary>
    class Alarm
    {
        public string Id = "";
        public string Text = "";
        public DateTime At;                 // 울릴 때 (내 PC 시각)
        public string Repeat = "none";      // none | daily | weekday | weekly
        public bool Done;                   // 울리고 끝났다 (반복이 아닐 때)

        public Dictionary<string, object> ToDict()
        {
            return new Dictionary<string, object> {
                { "id", Id },
                { "text", Text },
                { "at", At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) },
                { "repeat", Repeat },
                { "done", Done }
            };
        }

        public static Alarm FromDict(Dictionary<string, object> d)
        {
            if (d == null) return null;
            var a = new Alarm();
            object v;
            a.Id = d.TryGetValue("id", out v) && v != null ? Convert.ToString(v) : "";
            a.Text = d.TryGetValue("text", out v) && v != null ? Convert.ToString(v) : "";
            a.Repeat = d.TryGetValue("repeat", out v) && v != null ? Convert.ToString(v) : "none";
            a.Done = d.TryGetValue("done", out v) && v != null && Convert.ToBoolean(v);

            var at = d.TryGetValue("at", out v) && v != null ? Convert.ToString(v) : "";
            DateTime t;
            if (!DateTime.TryParseExact(at, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                                        DateTimeStyles.None, out t) &&
                !DateTime.TryParse(at, out t)) return null;
            a.At = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);

            if (string.IsNullOrEmpty(a.Id)) a.Id = Guid.NewGuid().ToString("N").Substring(0, 10);
            return a;
        }

        /// <summary>반복이면 다음 차례로 옮긴다. 반복이 아니면 false</summary>
        public bool Advance()
        {
            if (Repeat == "daily") { At = At.AddDays(1); return true; }
            if (Repeat == "weekly") { At = At.AddDays(7); return true; }
            if (Repeat == "weekday")
            {
                do { At = At.AddDays(1); }
                while (At.DayOfWeek == DayOfWeek.Saturday || At.DayOfWeek == DayOfWeek.Sunday);
                return true;
            }
            return false;
        }

        /// <summary>'12월 17일(수) 14:30' 처럼</summary>
        public string When()
        {
            string[] w = { "일", "월", "화", "수", "목", "금", "토" };
            var d = At;
            var today = DateTime.Now.Date;
            var day = d.Date == today ? "오늘"
                    : d.Date == today.AddDays(1) ? "내일"
                    : d.ToString("M월 d일", CultureInfo.InvariantCulture) + "(" + w[(int)d.DayOfWeek] + ")";
            return day + " " + d.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>알림 목록을 파일에 넣고 뺀다</summary>
    static class AlarmStore
    {
        public static string FilePath { get { return Path.Combine(Store.DataDir, "alarms.json"); } }

        public static List<Alarm> Load()
        {
            var list = new List<Alarm>();
            try
            {
                var json = Store.ReadText(FilePath);
                if (string.IsNullOrEmpty(json)) return list;
                var arr = Store.JS.Deserialize<List<Dictionary<string, object>>>(json);
                if (arr == null) return list;
                foreach (var d in arr)
                {
                    var a = Alarm.FromDict(d);
                    if (a != null) list.Add(a);
                }
            }
            catch { }
            return list;
        }

        public static void Save(List<Alarm> list)
        {
            try
            {
                var arr = new List<object>();
                foreach (var a in list) arr.Add(a.ToDict());
                Store.WriteText(FilePath, Store.JS.Serialize(arr));
            }
            catch { }
        }
    }

    /// <summary>때가 되면 뜨는 알림 창</summary>
    class AlarmPopup : Form
    {
        [DllImport("user32.dll")]
        static extern bool FlashWindow(IntPtr hWnd, bool bInvert);

        /// <summary>미루기를 고르면 몇 분 뒤인지, 그냥 닫으면 0</summary>
        public Action<int> OnSnooze;

        static readonly List<AlarmPopup> Open = new List<AlarmPopup>();

        public AlarmPopup(Alarm a, Icon ico)
        {
            Text = "짱디터 알림";
            if (ico != null) Icon = ico;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(360, 168);
            BackColor = ColorTranslator.FromHtml("#1b1e26");
            ForeColor = ColorTranslator.FromHtml("#dfe3ea");
            Font = new Font("Malgun Gothic", 9F);

            var head = new Label
            {
                Text = "⏰  짱디터 알림",
                Dock = DockStyle.Top,
                Height = 34,
                BackColor = ColorTranslator.FromHtml("#4da3ff"),
                ForeColor = Color.White,
                Font = new Font("Malgun Gothic", 10F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 0, 0)
            };

            var when = new Label
            {
                Text = a.When() + (a.Repeat == "none" ? "" : "   (" + RepeatName(a.Repeat) + ")"),
                Location = new Point(14, 44),
                Size = new Size(332, 18),
                ForeColor = ColorTranslator.FromHtml("#8c94a3")
            };

            var body = new Label
            {
                Text = string.IsNullOrEmpty(a.Text) ? "(내용 없음)" : a.Text,
                Location = new Point(14, 66),
                Size = new Size(332, 54),
                Font = new Font("Malgun Gothic", 11F),
                ForeColor = ColorTranslator.FromHtml("#dfe3ea")
            };

            Controls.Add(when);
            Controls.Add(body);
            Controls.Add(head);

            AddButton("확인", 248, 0);
            AddButton("1시간", 186, 60);
            AddButton("10분", 124, 10);
            AddButton("5분", 62, 5);

            // 열려 있는 알림 창들이 겹치지 않게 위로 쌓는다
            var wa = Screen.PrimaryScreen.WorkingArea;
            var n = Open.Count;
            Location = new Point(wa.Right - Width - 16,
                                 wa.Bottom - Height - 16 - n * (Height + 8));
            Open.Add(this);
            FormClosed += (s, e) => Open.Remove(this);
        }

        static string RepeatName(string r)
        {
            return r == "daily" ? "날마다" : r == "weekday" ? "평일마다"
                 : r == "weekly" ? "주마다" : "";
        }

        void AddButton(string text, int x, int minutes)
        {
            var b = new Button
            {
                Text = text,
                Location = new Point(x, 128),
                Size = new Size(56, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = ColorTranslator.FromHtml(minutes == 0 ? "#4da3ff" : "#232833"),
                ForeColor = minutes == 0 ? Color.White : ColorTranslator.FromHtml("#dfe3ea"),
                Font = new Font("Malgun Gothic", 9F)
            };
            b.FlatAppearance.BorderColor = ColorTranslator.FromHtml("#2c3240");
            b.Click += (s, e) =>
            {
                if (OnSnooze != null) OnSnooze(minutes);
                Close();
            };
            Controls.Add(b);
        }

        /// <summary>소리 내고 작업 표시줄을 깜빡여 눈에 띄게 한다</summary>
        public void Ring()
        {
            Show();
            try { SystemSounds.Exclamation.Play(); } catch { }
            try { FlashWindow(Handle, true); } catch { }
        }

        // 알림 창이 다른 창의 포커스를 뺏지 않도록 (일하다 글자가 엉뚱한 데 들어가는 것 방지)
        protected override bool ShowWithoutActivation { get { return true; } }
    }
}
