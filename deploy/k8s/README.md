# Kubernetes Deployment

## 1. Build Local Images

```bash
docker build -t catalog-api:v1 -f Services/Catalog/Catalog.Api/Dockerfile .
docker build -t gateway:v1 -f Platform.ApiGateway/Dockerfile .
```

## 2. Create Secrets (Outside Git)

```bash
kubectl create secret generic catalog-secrets \
  --from-literal=ConnectionStrings__CatalogDb="$CATALOG_DB"

kubectl create secret generic orders-secrets \
  --from-literal=ConnectionStrings__OrdersDb="$ORDERS_DB"

kubectl create secret generic gateway-secrets \
  --from-literal=JwtSettings__SecretKey="$JWT_SECRET_KEY"
```

## 3. Apply Manifests & Verify

```bash
kubectl apply -f deploy/k8s/
kubectl get pods,services
kubectl port-forward service/gateway 8080:80
curl http://localhost:8080/api/products
```
