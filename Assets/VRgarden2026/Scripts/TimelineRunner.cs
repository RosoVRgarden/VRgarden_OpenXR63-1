using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/// <summary>
/// Plays one Timeline for the trigger zones (one runner per Timeline, shared by every zone that uses it).
/// Saves resources: before and after playing, the characters' Animators are off (or the characters hidden).
/// </summary>
public class TimelineRunner
{
    public enum EndAction { HideCharacters, KeepLastPose, BackToFirstPose }

    static readonly Dictionary<PlayableDirector, TimelineRunner> s_Runners = new Dictionary<PlayableDirector, TimelineRunner>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ClearOnPlay() => s_Runners.Clear();

    /// <summary>The runner of this Timeline (made the first time it is asked for).</summary>
    public static TimelineRunner For(PlayableDirector director)
    {
        if (director == null) return null;
        if (!s_Runners.TryGetValue(director, out var r) || r.director == null) s_Runners[director] = r = new TimelineRunner(director);
        return r;
    }

    /// <summary>The runner of this Timeline if a trigger zone uses it, otherwise null.</summary>
    public static TimelineRunner Find(PlayableDirector director) =>
        director != null && s_Runners.TryGetValue(director, out var r) && r.director != null ? r : null;

    public readonly PlayableDirector director;
    public event System.Action started, finished;
    public bool isPlaying { get; private set; }
    public int loops { get; private set; } = 1;
    /// <summary>Loops already played in this playback.</summary>
    public int loopsDone => loops == 0 ? 0 : loops - m_LoopsLeft;

    readonly List<Animator> m_Animators = new List<Animator>();
    readonly List<Renderer> m_Renderers = new List<Renderer>();
    int m_LoopsLeft;
    bool m_Finishing, m_Ready;
    EndAction m_End;

    TimelineRunner(PlayableDirector d)
    {
        director = d;
        director.playOnAwake = false;
        director.extrapolationMode = DirectorWrapMode.None;   // stops at the end, so loops can be counted
        director.stopped += OnStopped;
        FindCharacters();
    }

    /// <summary>Waiting state before the first play: hidden, or frozen in the first pose. Done once.</summary>
    public void Prepare(bool hidden)
    {
        if (m_Ready) return;
        m_Ready = true;
        director.Stop();
        if (hidden) SetVisible(false);
        else Freeze(0);
    }

    public void Play(int loopCount, EndAction atTheEnd)
    {
        if (isPlaying) return;
        isPlaying = true;
        loops = loopCount;
        m_LoopsLeft = loopCount;
        m_End = atTheEnd;
        SetVisible(true);
        foreach (var a in m_Animators) if (a != null) a.enabled = true;
        director.time = 0;
        director.Play();
        started?.Invoke();
    }

    /// <summary>Stops now (a Stop zone, a bump…), with this end action. Also works on a Timeline playing on its own.</summary>
    public void Stop(EndAction how)
    {
        if (!isPlaying && director.state != PlayState.Playing) return;
        isPlaying = true;
        m_End = how;
        m_Finishing = true;
        director.Pause();          // keep the current frame for 'Keep last pose'
        Finished(how == EndAction.KeepLastPose ? director.time : 0);
    }

    void OnStopped(PlayableDirector d)
    {
        if (!isPlaying || m_Finishing) return;
        if (loops == 0 || --m_LoopsLeft > 0) { director.time = 0; director.Play(); return; }
        Finished(director.duration);
    }

    void Finished(double lastTime)
    {
        isPlaying = false;
        m_Finishing = false;
        switch (m_End)
        {
            case EndAction.HideCharacters: director.Stop(); SetVisible(false); break;
            case EndAction.KeepLastPose: Freeze(lastTime); break;
            case EndAction.BackToFirstPose: Freeze(0); break;
        }
        finished?.Invoke();
    }

    // Every object the Timeline animates. Hiding switches their renderers off (the Timeline is often on the character).
    void FindCharacters()
    {
        if (director.playableAsset == null) return;
        foreach (var output in director.playableAsset.outputs)
        {
            if (output.sourceObject is ActivationTrack) continue;      // the Timeline shows/hides those itself
            var b = output.sourceObject == null ? null : director.GetGenericBinding(output.sourceObject);
            GameObject go = b is Component c ? c.gameObject : b as GameObject;
            if (go == null) continue;
            foreach (var rend in go.GetComponentsInChildren<Renderer>(true))
                if (rend.enabled && rend.GetComponent<TimelineTrigger>() == null && !m_Renderers.Contains(rend)) m_Renderers.Add(rend);
            if (b is Animator a && !m_Animators.Contains(a))
            {
                a.cullingMode = AnimatorCullingMode.CullCompletely;    // no animation work when out of view
                m_Animators.Add(a);
            }
        }
    }

    // Poses the characters at this time, then switches their Animators off: the pose stays, the cost goes.
    void Freeze(double time)
    {
        foreach (var a in m_Animators) if (a != null) a.enabled = true;
        director.time = time;
        director.Evaluate();
        director.Pause();
        foreach (var a in m_Animators) if (a != null) a.enabled = false;
    }

    void SetVisible(bool on)
    {
        foreach (var rend in m_Renderers) if (rend != null) rend.enabled = on;
        if (!on) foreach (var a in m_Animators) if (a != null) a.enabled = false;
    }
}
