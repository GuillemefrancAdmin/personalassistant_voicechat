# Command model (« Commandes vocales »)

Short spoken commands (« pause », « continue », « stop »…) are recognized on the PC by [Vosk](https://alphacephei.com/vosk/)
with its small French model, limited to the command phrases, so they act in about 50 ms without Gemma.

```powershell
.\deploy\command-model\download.ps1
```

It puts `vosk-model-small-fr-0.22` (about 41 MB, Apache 2.0) in `models\commands\`, the default `COMMAND_MODEL`. Without it,
« Commandes vocales » still works from Gemma's transcript (a recording transcribed as exactly a command), only slower.
