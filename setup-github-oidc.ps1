#requires -Version 7.3

param(
    [string]$Repository = 'ruslandulina/orderflow-distributed-dotnet-react',
    [string]$ResourceGroup = 'rg-orderflow',
    [string]$AksCluster = 'aks-orderflow',
    [string]$Namespace = 'default'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# Run once after az login and gh auth login, with the intended subscription selected.
# The current user must be allowed to create apps, service principals, and role assignments.
$oidcSettings = gh api "repos/$Repository/actions/oidc/customization/sub" | ConvertFrom-Json
if (-not $oidcSettings.use_default -or [string]::IsNullOrWhiteSpace($oidcSettings.sub_claim_prefix)) {
    throw 'The repository must expose its default OIDC subject prefix. Check its OIDC subject customization settings.'
}

$account = az account show --output json | ConvertFrom-Json
$RG_ID = az group show --name $ResourceGroup --query id --output tsv
$cluster = az aks show --resource-group $ResourceGroup --name $AksCluster --output json | ConvertFrom-Json

# Create the application and its service principal. No client secret is needed for OIDC.
$APP_ID = az ad app create --display-name 'github-orderflow-deploy' --query appId --output tsv
$SP_ID = az ad sp create --id $APP_ID --query id --output tsv

# Contributor manages Azure resources; it does not grant Kubernetes data-plane permissions.
az role assignment create `
    --role 'Contributor' `
    --assignee-object-id $SP_ID `
    --assignee-principal-type ServicePrincipal `
    --scope $RG_ID `
    --output none

az role assignment create `
    --role 'AcrPush' `
    --assignee-object-id $SP_ID `
    --assignee-principal-type ServicePrincipal `
    --scope $RG_ID `
    --output none

if ($cluster.aadProfile.enableAzureRbac) {
    az role assignment create `
        --role 'Azure Kubernetes Service RBAC Writer' `
        --assignee-object-id $SP_ID `
        --assignee-principal-type ServicePrincipal `
        --scope "$($cluster.id)/namespaces/$Namespace" `
        --output none
} else {
    Write-Warning 'AKS Azure RBAC is not enabled. If the cluster uses Kubernetes RBAC with Entra ID, an administrator must authorize this service principal with a namespace RoleBinding.'
}

$federatedCredential = @{
    name = 'github-main-branch'
    issuer = 'https://token.actions.githubusercontent.com'
    subject = "$($oidcSettings.sub_claim_prefix):ref:refs/heads/main"
    audiences = @('api://AzureADTokenExchange')
}

# A JSON file avoids native command-line quoting issues on Windows.
$credentialFile = New-TemporaryFile
try {
    $federatedCredential | ConvertTo-Json | Set-Content -LiteralPath $credentialFile.FullName -Encoding utf8
    az ad app federated-credential create `
        --id $APP_ID `
        --parameters "@$($credentialFile.FullName)" `
        --output none
} finally {
    Remove-Item -LiteralPath $credentialFile.FullName -Force
}

Write-Host ''
Write-Host 'Add these repository secrets in GitHub Settings > Secrets and variables > Actions:'
Write-Host "AZURE_CLIENT_ID: $APP_ID"
Write-Host "AZURE_TENANT_ID: $($account.tenantId)"
Write-Host "AZURE_SUBSCRIPTION_ID: $($account.id)"
Write-Host ''
Write-Host 'Role assignments can take several minutes to propagate.'
