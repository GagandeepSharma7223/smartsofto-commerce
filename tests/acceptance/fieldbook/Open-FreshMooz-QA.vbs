Option Explicit
Dim shell, files, folder, node, command
Set shell = CreateObject("WScript.Shell")
Set files = CreateObject("Scripting.FileSystemObject")
folder = files.GetParentFolderName(WScript.ScriptFullName)
node = shell.ExpandEnvironmentStrings("%ProgramFiles%\nodejs\node.exe")
If Not files.FileExists(node) Then node = "node.exe"
command = Chr(34) & node & Chr(34) & " " & Chr(34) & files.BuildPath(folder, "fieldbook-server.cjs") & Chr(34) & " --open"
On Error Resume Next
shell.Run command, 0, False
If Err.Number <> 0 Then MsgBox "FreshMooz QA could not start. Node.js must be installed locally.", vbExclamation, "FreshMooz QA"
