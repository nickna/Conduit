FROM pytorch/pytorch:2.8.0-cuda12.8-cudnn9-runtime
RUN pip install --no-cache-dir diffusers==0.35.2 transformers==4.56.2 accelerate==1.10.1 \
    sentencepiece==0.2.1 protobuf==6.32.1 imageio==2.37.0 imageio-ffmpeg==0.6.0 \
    fastapi==0.116.1 uvicorn==0.35.0
ENV HF_HUB_OFFLINE=1 HF_HOME=/tmp/huggingface PYTHONDONTWRITEBYTECODE=1
WORKDIR /srv
COPY server.py .
USER 10001:10001
CMD ["uvicorn", "server:app", "--host", "0.0.0.0", "--port", "8000", "--no-access-log"]
