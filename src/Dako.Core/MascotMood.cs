using System;

namespace Dako.Core;

public enum MascotMood { Idle, Blink, Sleepy, Surprised, Celebrate, Looking }
public enum MascotCue { Blink, LongIdle, Look, Leave, Surprise, Celebrate, Finish }

public readonly record struct MascotState(MascotMood Mood)
{
    public MascotState Update(MascotCue cue) => new(cue switch
    {
        MascotCue.Celebrate => MascotMood.Celebrate,
        MascotCue.Surprise => MascotMood.Surprised,
        MascotCue.Finish or MascotCue.Leave => MascotMood.Idle,
        _ when Mood is MascotMood.Celebrate or MascotMood.Surprised => Mood,
        MascotCue.LongIdle => MascotMood.Sleepy,
        MascotCue.Look => MascotMood.Looking,
        MascotCue.Blink when Mood != MascotMood.Sleepy => MascotMood.Blink,
        _ => Mood
    });
}
