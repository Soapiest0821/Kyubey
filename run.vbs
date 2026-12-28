' Runs run.bat hidden (no console window) and reports a failed build.
' Kept in English: WSH reads BOM-less UTF-8 as ANSI.
Set sh = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
here = fso.GetParentFolderName(WScript.ScriptFullName)

code = sh.Run("""" & here & "\run.bat""", 0, True)

If code <> 0 Then
  MsgBox "Build failed (exit " & code & ")." & vbCrLf & _
         "See " & here & "\build.log", vbExclamation, "Kyubey"
End If
