using System;

namespace ValorantStretch
{
    internal enum AutomationStage
    {
        Idle,
        BridgeActive,
        WaitingForTarget,
        TargetActive,
        RestoredWaitingForExit
    }

    internal enum AutomationDecision
    {
        None,
        ApplyBridge,
        ApplyTarget,
        RestoreDesktop
    }

    internal sealed class AutomationStateMachine
    {
        private readonly int delaySeconds;
        private readonly int exitDebounceSeconds;
        private DateTime gameDetectedAt = DateTime.MinValue;
        private DateTime gameMissingSince = DateTime.MinValue;

        internal AutomationStage Stage { get; private set; }

        internal AutomationStateMachine(int targetDelaySeconds)
        {
            delaySeconds = Math.Max(0, targetDelaySeconds);
            exitDebounceSeconds = 3;
            Stage = AutomationStage.Idle;
        }

        internal AutomationDecision Update(bool loginProcessRunning, bool gameProcessRunning, DateTime now)
        {
            switch (Stage)
            {
                case AutomationStage.Idle:
                    if (!loginProcessRunning && !gameProcessRunning) return AutomationDecision.None;
                    Stage = gameProcessRunning ? AutomationStage.WaitingForTarget : AutomationStage.BridgeActive;
                    gameDetectedAt = gameProcessRunning ? now : DateTime.MinValue;
                    gameMissingSince = DateTime.MinValue;
                    return AutomationDecision.ApplyBridge;

                case AutomationStage.BridgeActive:
                    if (gameProcessRunning)
                    {
                        Stage = AutomationStage.WaitingForTarget;
                        gameDetectedAt = now;
                        gameMissingSince = DateTime.MinValue;
                    }
                    else if (!loginProcessRunning)
                    {
                        if (gameMissingSince == DateTime.MinValue) gameMissingSince = now;
                        if ((now - gameMissingSince).TotalSeconds >= 5)
                        {
                            Stage = AutomationStage.RestoredWaitingForExit;
                            return AutomationDecision.RestoreDesktop;
                        }
                    }
                    else gameMissingSince = DateTime.MinValue;
                    return AutomationDecision.None;

                case AutomationStage.WaitingForTarget:
                    if (gameProcessRunning)
                    {
                        gameMissingSince = DateTime.MinValue;
                        if ((now - gameDetectedAt).TotalSeconds >= delaySeconds)
                        {
                            Stage = AutomationStage.TargetActive;
                            return AutomationDecision.ApplyTarget;
                        }
                    }
                    else if (loginProcessRunning)
                    {
                        Stage = AutomationStage.BridgeActive;
                        gameDetectedAt = DateTime.MinValue;
                    }
                    else
                    {
                        if (gameMissingSince == DateTime.MinValue) gameMissingSince = now;
                        if ((now - gameMissingSince).TotalSeconds >= exitDebounceSeconds)
                        {
                            Stage = AutomationStage.RestoredWaitingForExit;
                            return AutomationDecision.RestoreDesktop;
                        }
                    }
                    return AutomationDecision.None;

                case AutomationStage.TargetActive:
                    if (gameProcessRunning)
                    {
                        gameMissingSince = DateTime.MinValue;
                        return AutomationDecision.None;
                    }
                    if (gameMissingSince == DateTime.MinValue) gameMissingSince = now;
                    if ((now - gameMissingSince).TotalSeconds >= exitDebounceSeconds)
                    {
                        Stage = AutomationStage.RestoredWaitingForExit;
                        return AutomationDecision.RestoreDesktop;
                    }
                    return AutomationDecision.None;

                case AutomationStage.RestoredWaitingForExit:
                    if (gameProcessRunning)
                    {
                        Stage = AutomationStage.WaitingForTarget;
                        gameDetectedAt = now;
                        gameMissingSince = DateTime.MinValue;
                        return AutomationDecision.ApplyBridge;
                    }
                    if (!loginProcessRunning)
                    {
                        Stage = AutomationStage.Idle;
                        gameDetectedAt = DateTime.MinValue;
                        gameMissingSince = DateTime.MinValue;
                    }
                    return AutomationDecision.None;
            }
            return AutomationDecision.None;
        }

        internal int GetRemainingDelaySeconds(DateTime now)
        {
            if (Stage != AutomationStage.WaitingForTarget || gameDetectedAt == DateTime.MinValue) return 0;
            return Math.Max(0, delaySeconds - (int)Math.Floor((now - gameDetectedAt).TotalSeconds));
        }

        internal void Reset()
        {
            Stage = AutomationStage.Idle;
            gameDetectedAt = DateTime.MinValue;
            gameMissingSince = DateTime.MinValue;
        }
    }
}
