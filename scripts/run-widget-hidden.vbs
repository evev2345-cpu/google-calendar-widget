Option Explicit

Dim fso, shell, scriptDir, repoRoot, pythonwPath, widgetPath, cmd
Set fso = CreateObject("Scripting.FileSystemObject")
Set shell = CreateObject("WScript.Shell")

scriptDir = fso.GetParentFolderName(WScript.ScriptFullName)
repoRoot = fso.GetParentFolderName(scriptDir)
pythonwPath = fso.BuildPath(repoRoot, ".venv\Scripts\pythonw.exe")
widgetPath = fso.BuildPath(repoRoot, "widget\run_widget.py")

If Not fso.FileExists(pythonwPath) Then
    WScript.Quit 1
End If

If Not fso.FileExists(widgetPath) Then
    WScript.Quit 1
End If

shell.CurrentDirectory = repoRoot
cmd = """" & pythonwPath & """ """ & widgetPath & """"
shell.Run cmd, 0, False
