# Speaker model

The "Reconnaître les voix" option needs one speaker-embedding model (about 25 MB, WeSpeaker ResNet34 trained on VoxCeleb, run by sherpa-onnx on the CPU). It is not committed.

```powershell
.\deploy\speaker-model\download.ps1
```

The file goes to `models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx`, which is the default of `SPEAKER_MODEL`. The script does nothing if the file is already there. Voice profiles made with one model can't be used with another: enrol again after changing `SPEAKER_MODEL`.
