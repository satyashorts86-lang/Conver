using System.Collections.ObjectModel;

namespace Conver.Core;

/// <summary>Batch queue: parallel jobs, pause/resume (processes are really suspended), cancel, retry.</summary>
public class JobQueue
{
    public ObservableCollection<Job> Jobs { get; } = new();
    public int MaxParallel { get; set; } = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 4));
    public bool Paused { get; private set; }
    public event Action<Job> Finished;
    public event Action Changed;
    readonly object _lock = new();
    readonly Action<Action> _ui;

    public JobQueue(Action<Action> uiInvoke) { _ui = uiInvoke ?? (a => a()); }

    public void Add(Job j) { j.Status = JobStatus.Waiting; Jobs.Add(j); Pump(); }
    public void AddRange(IEnumerable<Job> js) { foreach (var j in js) { j.Status = JobStatus.Waiting; Jobs.Add(j); } Pump(); }

    public int Running => Jobs.Count(j => j.Status == JobStatus.Running);
    public double Overall
    {
        get
        {
            var act = Jobs.Where(j => j.Status != JobStatus.Canceled).ToList();
            if (act.Count == 0) return 0;
            return act.Sum(j => j.Status is JobStatus.Done or JobStatus.Failed ? 1 : j.Progress) / act.Count;
        }
    }

    public void Pump()
    {
        lock (_lock)
        {
            if (Paused) return;
            while (Running < MaxParallel)
            {
                var next = Jobs.FirstOrDefault(j => j.Status == JobStatus.Waiting);
                if (next == null) break;
                Start(next);
            }
        }
        Changed?.Invoke();
    }

    void Start(Job j)
    {
        j.Status = JobStatus.Running; j.Progress = 0; j.Error = null; j.Speed = null; j.Note = null; j.Started = DateTime.Now;
        j.Cts = new CancellationTokenSource();
        var ct = j.Cts.Token;
        Task.Run(async () =>
        {
            try
            {
                await Converter.Run(j, ct);
                j.Progress = 1; j.Speed = null; j.Status = JobStatus.Done;
            }
            catch (OperationCanceledException) { j.Status = JobStatus.Canceled; }
            catch (Exception ex) when (ct.IsCancellationRequested) { _ = ex; j.Status = JobStatus.Canceled; }
            catch (ConvertException ex) { j.Error = ex.Message; j.Status = JobStatus.Failed; ErrorLog.Log($"Ошибка: {j.Title} ({j.Route}) — {ex.Message}"); }
            catch (Exception ex) { j.Error = ex.Message; j.Status = JobStatus.Failed; ErrorLog.Log($"Сбой: {j.Title} ({j.Route})", ex); }
            finally
            {
                j.Finished = DateTime.Now; j.Proc = null; j.Speed = null;
                _ui(() => { Finished?.Invoke(j); Pump(); });
            }
        });
    }

    public void Pause()
    {
        lock (_lock)
        {
            Paused = true;
            foreach (var j in Jobs.Where(x => x.Status == JobStatus.Running).ToList()) { if (j.Proc != null) Engines.Suspend(j.Proc); j.Status = JobStatus.Paused; }
        }
        Changed?.Invoke();
    }
    public void Resume()
    {
        lock (_lock)
        {
            Paused = false;
            foreach (var j in Jobs.Where(x => x.Status == JobStatus.Paused).ToList()) { if (j.Proc != null) Engines.Resume(j.Proc); j.Status = JobStatus.Running; }
        }
        Pump();
    }
    public void Cancel(Job j)
    {
        if (j.Status == JobStatus.Waiting) { j.Status = JobStatus.Canceled; Changed?.Invoke(); return; }
        if (j.Status == JobStatus.Paused && j.Proc != null) Engines.Resume(j.Proc);
        j.Cts?.Cancel();
    }
    public void CancelAll() { foreach (var j in Jobs.Where(x => x.CanCancel).ToList()) Cancel(j); }
    public void Retry(Job j) { if (!j.CanRetry) return; j.Status = JobStatus.Waiting; j.Progress = 0; j.Error = null; Pump(); }
    public void RetryFailed() { foreach (var j in Jobs.Where(x => x.Status == JobStatus.Failed).ToList()) { j.Status = JobStatus.Waiting; j.Progress = 0; j.Error = null; } Pump(); }
    public void ClearFinished() { foreach (var j in Jobs.Where(x => x.Status is JobStatus.Done or JobStatus.Canceled).ToList()) Jobs.Remove(j); Changed?.Invoke(); }
}
