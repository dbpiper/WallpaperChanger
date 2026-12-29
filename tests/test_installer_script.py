"""Static contract for the Inno Setup script (tools/WallpaperChanger.iss).

Inno's Restart Manager settings only affect Setup. Its uninstaller deletes
files directly, so with WallpaperChanger running in the tray (WM_CLOSE only
hides it) the exe survives DeleteFile and the install directory is left half
removed. These checks pin the uninstall-only forced-stop path that prevents
that regression. They do not replace a real uninstall run.
"""
from __future__ import annotations

import re
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
ISS = REPO_ROOT / "tools" / "WallpaperChanger.iss"


class InstallerUninstallContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.text = ISS.read_text(encoding="utf-8")
        cls.setup_part, sep, cls.code = cls.text.partition("[Code]")
        if not sep:
            cls.code = ""

    def test_script_has_uninstall_code_section(self):
        self.assertTrue(self.code, "WallpaperChanger.iss needs a [Code] section")
        # Restart Manager is a Setup feature only; the comment must not tempt
        # anyone to "fix" uninstall by toggling CloseApplications.
        self.assertIn("CloseApplications=force", self.setup_part)
        self.assertIn("RestartApplications=no", self.setup_part)

    def test_forced_stop_enumerates_by_image_path_under_app(self):
        self.assertIn("function IsInstalledImage(const ImagePath: String): Boolean;", self.code)
        self.assertIn("AppDir := AddBackslash(ExpandConstant('{app}'));", self.code)
        self.assertIn(
            "Result := Pos(Lowercase(AppDir), Lowercase(ImagePath)) = 1;", self.code
        )
        self.assertIn("function TerminateInstalledProcesses: Boolean;", self.code)
        self.assertIn("TH32CS_SNAPPROCESS", self.code)
        self.assertIn("WinProcess32First(Snapshot, Entry)", self.code)
        self.assertIn("WinProcess32Next(Snapshot, Entry)", self.code)
        self.assertIn("WinQueryFullProcessImageName(ProcessHandle, 0, ImagePath, ImageSize)", self.code)
        self.assertIn("IsInstalledImage(ImagePath)", self.code)
        # Inno's own unins*.exe may live in {app}; never kill it mid-uninstall.
        self.assertIn("(Copy(FileName, 1, 5) <> 'unins')", self.code)

    def test_each_target_is_terminated_and_awaited_as_signaled(self):
        start = self.code.index("function TerminateInstalledProcesses: Boolean;")
        end = self.code.index("function InitializeUninstall(): Boolean;")
        body = self.code[start:end]
        self.assertIn(
            "PROCESS_TERMINATE or PROCESS_SYNCHRONIZE or PROCESS_QUERY_LIMITED_INFORMATION",
            body,
        )
        self.assertIn("WinTerminateProcess(ProcessHandle, 1);", body)
        self.assertIn("WaitResult := WinWaitForSingleObject(ProcessHandle, KILL_WAIT_MS);", body)
        self.assertIn("if WaitResult <> WAIT_SIGNALED then", body)
        self.assertIn("Result := False;", body)
        self.assertIn("WinCloseHandle(ProcessHandle);", body)
        self.assertIn("WinCloseHandle(Snapshot);", body)

    def test_kill_happens_after_confirmation_before_file_deletion(self):
        self.assertIn("procedure CurUninstallStepChanged(UninstallStep: TUninstallStep);", self.code)
        hook = self.code[self.code.index("procedure CurUninstallStepChanged"):]
        self.assertIn("if UninstallStep = usUninstall then", hook)
        self.assertIn("if not TerminateInstalledProcesses then", hook)
        self.assertIn("RaiseException(CustomMessage('UninstallKillFailed'));", hook)
        # Callback order: terminate processes first, only then remove autostart.
        self.assertLess(hook.index("TerminateInstalledProcesses"), hook.index("DeleteFile("))
        self.assertIn("chinesesimplified.UninstallKillFailed=", self.setup_part)

    def test_initialize_uninstall_never_prompts_or_kills(self):
        init = self.code[
            self.code.index("function InitializeUninstall(): Boolean;") :
            self.code.index("procedure CurUninstallStepChanged")
        ]
        self.assertRegex(init, r"begin\s+Result := True;\s+end;")
        lowered = init.lower()
        for forbidden in ("terminate", "msgbox", "askapptoexit", "postmessage", "taskkill"):
            self.assertNotIn(forbidden, lowered)

    def test_only_uninstall_path_terminates_processes(self):
        # Single WinTerminateProcess call, living in TerminateInstalledProcesses.
        calls = re.findall(r"(?m)^[ \t]*WinTerminateProcess\s*\(", self.code)
        self.assertEqual(len(calls), 1, calls)
        self.assertEqual(
            len(re.findall(r"\bTerminateInstalledProcesses\b", self.code)), 2
        )  # one declaration + one call from CurUninstallStepChanged
        lowered = self.text.lower()
        for forbidden in ("taskkill", "stop-process", "process.kill", "process.getprocesses", "psutil"):
            self.assertNotIn(forbidden, lowered)
        self.assertNotIn("uninsrestartdelete", self.setup_part.lower())

    def test_runtime_autostart_registration_is_cleaned_not_user_data(self):
        self.assertIn(
            "DeleteFile(ExpandConstant('{userstartup}\\{#MyAppName}.lnk'));", self.code
        )
        self.assertNotIn("[Uninstalldelete]", self.setup_part.lower())
        # Program data / cache stays; nothing here points at LOCALAPPDATA.
        self.assertNotIn("{localappdata}", self.code.lower())

    def test_installer_disables_auto_accent_color(self):
        # With AutoColorization on, every wallpaper switch re-extracts the
        # accent color and stalls input while playing the device chime.
        self.assertIn("[Registry]", self.setup_part)
        self.assertRegex(
            self.setup_part,
            r'Root:\s*HKCU;\s*Subkey:\s*"Control Panel\\Desktop";\s*'
            r'ValueType:\s*dword;\s*ValueName:\s*"AutoColorization";\s*'
            r'ValueData:\s*"0"',
        )


if __name__ == "__main__":
    unittest.main()
