' C# version launcher: runs run-cs.bat hidden (no console window) and reports a failed build.
' Kept in English for the same reason as restart.vbs (WSH reads BOM-less UTF-8 as ANSI).
Set sh = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
here = fso.GetParentFolderName(WScript.ScriptFullName)

code = sh.Run("""" & here & "\run-cs.bat""", 0, True)

If code <> 0 Then
  MsgBox "Build failed (exit " & code & ")." & vbCrLf & _
         "See " & here & "\dotnet\build.log", vbExclamation, "Kyubey (C#)"
End If
