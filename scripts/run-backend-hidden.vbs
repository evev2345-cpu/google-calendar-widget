Option Explicit

Dim fso, shell, scriptDir, repoRoot, pythonwPath, runnerPath, cmd
Set fso = CreateObject("Scripting.FileSystemObject")
Set shell = CreateObject("WScript.Shell")

scriptDir = fso.GetParentFolderName(WScript.ScriptFullName)
repoRoot = fso.GetParentFolderName(scriptDir)
pythonwPath = fso.BuildPath(repoRoot, ".venv\Scripts\pythonw.exe")
runnerPath = fso.BuildPath(repoRoot, "backend\run_server.py")

If Not fso.FileExists(pythonwPath) Then
    WScript.Quit 1
End If

If Not fso.FileExists(runnerPath) Then
    WScript.Quit 1
End If

shell.CurrentDirectory = repoRoot
cmd = """" & pythonwPath & """ """ & runnerPath & """"
shell.Run cmd, 0, False
