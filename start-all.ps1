<#
.SYNOPSIS
    一键启动 MES 模拟平台三个服务：MES.Server、MES.Web、MES.EdgeGateway。

.DESCRIPTION
    每个服务在独立的 PowerShell 窗口中运行，便于查看日志和单独关闭。
    启动前会检查端口，已在运行的服务自动跳过；启动后执行健康检查。

.PARAMETER Build
    启动前先构建整个解决方案。

.EXAMPLE
    .\start-all.ps1

.EXAMPLE
    .\start-all.ps1 -Build
#>
[CmdletBinding()]
param(
    [switch]$Build
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

if ($Build) {
    Write-Host '正在构建 MES.sln ...' -ForegroundColor Cyan
    dotnet build MES.sln -v minimal
    if ($LASTEXITCODE -ne 0) {
        Write-Host '构建失败，已终止启动。' -ForegroundColor Red
        exit 1
    }
}

$services = @(
    [pscustomobject]@{ Name = 'MES.Server';      Project = 'src\MES.Server';      Port = 55129; Url = 'http://localhost:55129/api/health'; Profile = '' },
    [pscustomobject]@{ Name = 'MES.Web';         Project = 'src\MES.Web';         Port = 7280;  Url = 'https://localhost:7280/';          Profile = 'https' },
    [pscustomobject]@{ Name = 'MES.EdgeGateway'; Project = 'src\MES.EdgeGateway'; Port = 8080;  Url = 'http://localhost:8080/login';      Profile = '' }
)

foreach ($svc in $services) {
    $probe = Test-NetConnection 127.0.0.1 -Port $svc.Port -WarningAction SilentlyContinue
    if ($probe.TcpTestSucceeded) {
        Write-Host ("[跳过] {0} 已在运行（端口 {1} 已监听）" -f $svc.Name, $svc.Port) -ForegroundColor Yellow
        continue
    }

    $runArgs = "run --project $($svc.Project) --no-build"
    if ($svc.Profile) { $runArgs = "$runArgs --launch-profile $($svc.Profile)" }

    Write-Host ("[启动] {0} ..." -f $svc.Name) -ForegroundColor Cyan
    Start-Process -FilePath 'powershell' -ArgumentList '-NoExit', '-Command', "Set-Location '$root'; dotnet $runArgs"
}

Write-Host ''
Write-Host '等待服务就绪 ...' -ForegroundColor Cyan

foreach ($svc in $services) {
    $code = ''
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline) {
        $code = & curl.exe -s -k -o NUL -w '%{http_code}' --max-time 5 $svc.Url 2>$null
        if ($code -eq '200') { break }
        Start-Sleep -Milliseconds 500
    }

    if ($code -eq '200') {
        Write-Host ("[就绪] {0} -> {1}" -f $svc.Name, $svc.Url) -ForegroundColor Green
    }
    else {
        Write-Host ("[未就绪] {0}，请查看对应的 PowerShell 窗口日志。" -f $svc.Name) -ForegroundColor Red
    }
}

Write-Host ''
Write-Host '启动流程完成。' -ForegroundColor Cyan
