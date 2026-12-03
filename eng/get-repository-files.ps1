#Requires -Version 7.0
param([Parameter(Mandatory)] [string] $Root)
# Include new documents during local review, but never satisfy links with ignored build output.
git -C $Root -c core.quotePath=false ls-files --cached --others --exclude-standard
if($LASTEXITCODE -ne 0) {
    throw 'Cannot enumerate repository files.'
}
