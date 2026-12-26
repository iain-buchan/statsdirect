using System;
using System.Windows.Forms;
using StatsDirect.UI.ToolWindows;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Globalization;

namespace StatsDirect.UI
{
    public partial class frmAbout : Form, IKeepsToolsInPlace
    {
        private OperatingSystem osInfo;
        private bool m95;
        private bool m98;
        private bool mMe;
        private bool mNt;
        private bool m_2K;
        private bool mXP;
        private bool mVista;
        private bool m7;
        private bool m8;
        private bool m81;
        private bool m10;
        private string licenceOpening;

        public frmAbout()
        {
            InitializeComponent();
        }

        private void cmdOK_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void lblVisit_Click(object sender, EventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://www.statsdirect.com/Download.aspx") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                // Almost-silent fail
                Debug.Print("Couldn't launch process to navigate to web site: " + ex.Message);
            }
        }

        private void frmAbout_Shown(object sender, EventArgs e)
        {
            RefreshVersion();
            RefreshSysInfo();
            RefreshLicence();
        }

        /// <summary>
        /// Show the licence that is installed with the program, so that there is one text and not a second copy here to fall out of step with it.
        /// The form's own text, a short statement of the same thing, opens the box, so that a reader first sees what the licence is
        /// and not a heading from inside it. The full texts follow it with their words unchanged; only the line breaks inside their
        /// paragraphs are taken out (see <see cref="UnwrapParagraphs"/>). The form's own text stays alone if the files cannot be read.
        /// </summary>
        private void RefreshLicence()
        {
            try
            {
                string opening = licenceOpening ??= txtLicense.Text;
                string licence = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "LICENSE.txt"));
                string notices = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt"));
                string text = opening.TrimEnd() + "\n\nBoth files are shown in full below.\n\n\n" + UnwrapParagraphs(licence).TrimEnd() + "\n\n\n" + UnwrapParagraphs(notices).TrimEnd();
                txtLicense.Text = text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
            }
            catch (Exception)
            {
                // Keep the form's own text.
            }
        }

        private static readonly System.Text.RegularExpressions.Regex ListItemStart =
            new System.Text.RegularExpressions.Regex(@"^(\d+\.|[-*]|\([a-z0-9]+\)|[a-z]\))\s", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>
        /// The licence files are wrapped at about 80 characters, for reading as plain text. The box is narrower than that, so a wrapped
        /// line breaks a second time and leaves a word or two on a line of its own. This joins the lines of a wrapped paragraph again, and
        /// the box wraps them at its own width. No word is added, removed or moved, and blank lines stay where they are.
        /// A line break is kept where it was meant: where the next word would have fitted on the line (a heading, a copyright line, a short
        /// entry), after a line of one word (a web address on its own), before a list item or a copyright line, where the next line is
        /// indented less, and everywhere in a block that has no line of 60 characters.
        /// </summary>
        public static string UnwrapParagraphs(string text)
        {
            string[] lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            var shown = new System.Collections.Generic.List<string>(lines.Length);
            int at = 0;
            while (at < lines.Length)
            {
                if (string.IsNullOrWhiteSpace(lines[at]))
                {
                    shown.Add(lines[at++]);
                    continue;
                }
                int end = at, width = 0;
                for (; end < lines.Length && !string.IsNullOrWhiteSpace(lines[end]); end++)
                    width = Math.Max(width, lines[end].TrimEnd().Length);
                var paragraph = new System.Text.StringBuilder(lines[at].TrimEnd());
                for (int next = at + 1; next < end; next++)
                {
                    if (ContinuesParagraph(lines[next - 1].TrimEnd(), lines[next].TrimEnd(), width))
                    {
                        paragraph.Append(' ').Append(lines[next].Trim());
                    }
                    else
                    {
                        shown.Add(paragraph.ToString());
                        paragraph = new System.Text.StringBuilder(lines[next].TrimEnd());
                    }
                }
                shown.Add(paragraph.ToString());
                at = end;
            }
            return string.Join("\n", shown);
        }

        /// <summary>Whether the break between two lines of one block was made by wrapping. width is the block's longest line.</summary>
        private static bool ContinuesParagraph(string line, string nextLine, int width)
        {
            const int shortBlock = 60, slack = 12;   // wrapped text is ragged: a line may end this far short of the block's longest line
            string next = nextLine.TrimStart();
            int space = next.IndexOf(' ');
            string firstWord = space < 0 ? next : next.Substring(0, space);
            if (width < shortBlock || line.Length + 1 + firstWord.Length <= width - slack)
                return false;
            if (line.Trim().IndexOf(' ') < 0 || Indent(nextLine) < Indent(line))
                return false;
            return !next.StartsWith("Copyright", StringComparison.Ordinal) && !ListItemStart.IsMatch(next);
        }

        private static int Indent(string line) => line.Length - line.TrimStart().Length;

        private void RefreshSysInfo()
        {
            osInfo = Environment.OSVersion;
            switch (osInfo.Platform)
            {
                case PlatformID.Win32Windows:
                    // No check on major version!
                    // Flags are additive.  Test for highest need, or lowest acceptable.
                    m95 = true;
                    m98 = osInfo.Version.Minor >= 10;
                    mMe = (osInfo.Version.Build & 0xffff) >= 3000;
                    break;
                case PlatformID.Win32NT:
                    mNt = true;
                    m_2K = osInfo.Version.Major >= 5;
                    mXP = osInfo.Version.Major >= 5 && osInfo.Version.Minor >= 1;
                    mVista = osInfo.Version.Major >= 6;
                    m7 = osInfo.Version.Major >= 6 && osInfo.Version.Minor >= 1;
                    m8 = osInfo.Version.Major >= 6 && osInfo.Version.Minor >= 2;
                    m81 = osInfo.Version.Major >= 6 && osInfo.Version.Minor >= 3;
                    m10 = osInfo.Version.Major >= 10;
                    break;
            }

            string clrVersion = Environment.Version.ToString();
            string bitness = ", unknown bitness";
            switch (IntPtr.Size)
            {
                case 4:
                    bitness = "32-bit";
                    break;
                case 8:
                    bitness = "64-bit";
                    break;
                    // Default: Do nothing
            }
            string version = Platform + " v" + osInfo.Version.Major + "." + osInfo.Version.Minor + "." + osInfo.Version.Build + " " + osInfo.ServicePack + ", CLR " + clrVersion + " " + bitness;
            lblSysInfo.Text = version;
        }

        private void RefreshVersion()
        {
            System.Reflection.Assembly mainAssembly = GetType().Assembly;
            string mainFileName = mainAssembly.Location;
            DateTime touchTime = System.IO.File.GetLastWriteTime(mainFileName);
            string version = mainAssembly.FullName;
            if (version.Contains("Version="))
            {
                int versionPos = version.IndexOf("Version=", StringComparison.Ordinal);
                version = version.Substring(versionPos + 8);
                int spacePos = version.IndexOf(',');
                version = version.Substring(0, spacePos);
                // It's a 4-number version. Chop the fourth number off as we don't use it.
                int lastDot = version.LastIndexOf('.');
                if (lastDot >= 0)
                    version = version.Substring(0, lastDot);
            }
            version += " (" + touchTime.ToString("d") + ")";
            lblVersion.Text = "Version: " + version;
        }

        public string Platform
        {
            get
            {
                if (mMe)
                    return "Windows Me";
                if (m98)
                    return "Windows 98";
                if (m95)
                    return "Windows 95";
                if (m10)
                    return "Windows 10";
                if (m81)
                    return "Windows 8.1";
                if (m8)
                    return "Windows 8";
                if (m7)
                    return "Windows 7";
                if (mVista)
                    return "Windows Vista";
                if (mXP)
                    return "Windows XP";
                if (m_2K)
                    return "Windows 2000";
                if (mNt)
                    return "Windows NT";
                return "Unknown platform";
            }
        }
    }
}
