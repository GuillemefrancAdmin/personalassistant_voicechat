# Moved

This service now runs in the llama-swap compose project, together with llama-swap
and the other GPU 0 model, so they start and stop together:

    D:\Github\inferenceEngine\llama-swap\local-deploy\docker-compose.yml

Start it with `docker compose up -d` in that folder, or with `deploy\start-all.ps1`.
The old file is kept as docker-compose.yml.moved for reference; do not run it
(same container name and port).
