using TextFlow.Contracts.Privacy;
using TextFlow.VoiceWorker;

CrashDumps.KeepDisabled(); // the audio and the text of the phrase are in this process
return await WorkerHost.RunAsync(args).ConfigureAwait(false);
