#Requires -Version 7.2
param([Parameter(Mandatory)][string]$Directory)

$unexpected = Get-ChildItem -LiteralPath $Directory -File -Recurse |
    Where-Object Name -Match '^(DirectML|onnxruntime).*\.dll$|^Microsoft\.Windows\.(AI|MachineLearning|Search)([.-]|$)'
if ($unexpected) {
    throw "Unexpected AI, ML or Search files: $($unexpected.Name -join ', ')"
}
