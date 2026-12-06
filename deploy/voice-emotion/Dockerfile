# Speech emotion recognition service (« Détecter l'émotion dans la voix »), CPU only.
# Built and run by the llama-swap compose project (D:\Github\inferenceEngine\llama-swap\local-deploy),
# whose docker-compose.yml points its build context at this folder. See README.md.
FROM python:3.11-slim

RUN apt-get update \
 && apt-get install -y --no-install-recommends libsndfile1 curl \
 && rm -rf /var/lib/apt/lists/*

WORKDIR /app
# CPU wheels of torch/torchaudio first, so funasr does not pull the CUDA ones.
RUN pip install --no-cache-dir torch torchaudio --index-url https://download.pytorch.org/whl/cpu
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
COPY server.py .

# Weights are downloaded on first start into /models (a host folder), then read from there.
ENV HF_HOME=/models/huggingface \
    MODELSCOPE_CACHE=/models/modelscope \
    PYTHONUNBUFFERED=1 \
    CUDA_VISIBLE_DEVICES=""

EXPOSE 8096
HEALTHCHECK --interval=30s --timeout=5s --start-period=600s --retries=3 \
  CMD curl -sf http://localhost:8096/health || exit 1
CMD ["uvicorn", "server:app", "--host", "0.0.0.0", "--port", "8096", "--no-access-log"]
