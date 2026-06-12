Add-Type -AssemblyName System.Drawing
$cp = New-Object System.CodeDom.Compiler.CompilerParameters
$cp.CompilerOptions = '/unsafe'
[void]$cp.ReferencedAssemblies.Add('System.dll')
[void]$cp.ReferencedAssemblies.Add('System.Drawing.dll')
Add-Type -Path "$PSScriptRoot\ImgOps.cs" -CompilerParameters $cp
