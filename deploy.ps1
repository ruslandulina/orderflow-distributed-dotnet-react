# Supply these credentials through the process environment, not this script.
foreach ($name in @('MSSQL_SA_PASSWORD', 'RABBITMQ_DEFAULT_USER', 'RABBITMQ_DEFAULT_PASS')) {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
        throw "Set $name in the process environment before deploying."
    }
}

# 1. Create Resource Group
az group create --name rg-orderflow --location westeurope

# Register required Azure providers for my trial subscription (if not already registered)
az provider register --namespace Microsoft.ContainerRegistry
az provider register --namespace Microsoft.ContainerService
az provider register --namespace Microsoft.Network
az provider register --namespace Microsoft.KeyVault
# Check registration state of the providers
# az provider show -n Microsoft.ContainerRegistry --query "registrationState"

# 2. Create Azure Container Registry (ACR)
az acr create --resource-group rg-orderflow --name orderflowacr2026 --sku Basic

# 3. Create Azure Kubernetes Service (AKS) cluster with ACR integration and App Routing enabled. Standard_B2s is minimal for AKS.
az aks create --resource-group rg-orderflow --name aks-orderflow --node-count 1 --node-vm-size standard_b2s_v2 --attach-acr orderflowacr2026 --enable-app-routing --generate-ssh-keys

# 4. Build and push Docker images directly in Azure Cloud (no local push needed). These commands are blocked in trial subscription
az acr build --registry orderflowacr2026 --image orderflow-migrator:v1 -f migrator.dockerfile .
az acr build --registry orderflowacr2026 --image orderflow-api:v1 -f OrderFlow.Api/Dockerfile .
az acr build --registry orderflowacr2026 --image orderflow-worker:v1 -f OrderFlow.Worker/Dockerfile .
az acr build --registry orderflowacr2026 --image orderflow-client:v1 --build-arg VITE_API_BASE_URL="" ./client

# workaround build locally and push to ACR due to trial subscription restrictions
# az acr login --name orderflowacr2026
# docker build -f migrator.dockerfile -t orderflowacr2026.azurecr.io/orderflow-migrator:v1 .
# docker push orderflowacr2026.azurecr.io/orderflow-migrator:v1

# docker build -f OrderFlow.Api/Dockerfile -t orderflowacr2026.azurecr.io/orderflow-api:v1 .
# docker push orderflowacr2026.azurecr.io/orderflow-api:v1

# docker build -f OrderFlow.Worker/Dockerfile -t orderflowacr2026.azurecr.io/orderflow-worker:v1 .
# docker push orderflowacr2026.azurecr.io/orderflow-worker:v1

# docker build -f client/Dockerfile --build-arg VITE_API_BASE_URL="" -t orderflowacr2026.azurecr.io/orderflow-client:v1 ./client
# docker push orderflowacr2026.azurecr.io/orderflow-client:v1

# 5. Connect kubectl to your AKS cluster
az aks get-credentials --resource-group rg-orderflow --name aks-orderflow --overwrite-existing

# 6. Create Azure Key Vault with RBAC authorization enabled
az keyvault create --name kv-orderflow-2026 --resource-group rg-orderflow --location swedencentral --enable-rbac-authorization true

# 7. Assign Key Vault Secrets Officer role to the current user for the Key Vault	
$USER_ID = az ad signed-in-user show --query id -o tsv
$KV_ID = az keyvault show --name kv-orderflow-2026 --resource-group rg-orderflow --query id -o tsv
az role assignment create --role "Key Vault Secrets Officer" --assignee $USER_ID --scope $KV_ID

# 8. Store secrets in Azure Key Vault
$sqlPassword = $env:MSSQL_SA_PASSWORD.Replace('"', '""')
$sqlConnectionString = "Server=sqlserver-service,1433;Database=OrderFlowDb;User Id=sa;Password=`"$sqlPassword`";TrustServerCertificate=True;"
az keyvault secret set --vault-name kv-orderflow-2026 --name "SqlConnectionString" --value $sqlConnectionString --output none
az keyvault secret set --vault-name kv-orderflow-2026 --name "SqlSaPassword" --value $env:MSSQL_SA_PASSWORD --output none
az keyvault secret set --vault-name kv-orderflow-2026 --name "RabbitMqUser" --value $env:RABBITMQ_DEFAULT_USER --output none
az keyvault secret set --vault-name kv-orderflow-2026 --name "RabbitMqPass" --value $env:RABBITMQ_DEFAULT_PASS --output none

# 9. Enable Azure Key Vault Secrets Store CSI Driver addon for AKS	
az aks enable-addons --addons azure-keyvault-secrets-provider --name aks-orderflow --resource-group rg-orderflow

# 10. Get the client ID of the managed identity used by the Azure Key Vault Secrets Store CSI Driver addon
#IDENTITY_CLIENT_ID=$(az aks show -g rg-orderflow -n aks-orderflow --query addonProfiles.azureKeyvaultSecretsProvider.identity.clientId -o tsv) ##ce2d7884-eacb-4dc7-aba0-c02299302d8a
#az role assignment create --role "Key Vault Secrets User" --assignee $IDENTITY_CLIENT_ID --scope $KV_ID

# 11. Get the tenant ID of the current Azure account
az account show --query tenantId -o tsv #f400b548-283d-406a-82f0-3b753564407c

# 12. Apply Kubernetes manifests for Azure Key Vault Secrets Store CSI Driver
kubectl apply -f k8s/00-secret-provider.yaml
# 13. Apply Kubernetes manifests for infrastructure components (SQL Server, RabbitMQ, etc.)
kubectl apply -f k8s/01-infra.yaml
# 14. Apply Kubernetes manifests for database migration job
kubectl apply -f k8s/02-migration-job.yaml
# 15. Apply Kubernetes manifests for application components (API, Worker, Client)
kubectl apply -f k8s/03-apps.yaml

kubectl get ingress

# Apply Kubernetes manifests
kubectl apply -f k8s/

# Stop the AKS cluster to save costs when not in use
az aks stop --name aks-orderflow --resource-group rg-orderflow
