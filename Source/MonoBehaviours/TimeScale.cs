using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Modding;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using UnityEngine;

namespace DebugMod.MonoBehaviours
{
    public class TimeScale:MonoBehaviour
    {
         public void Awake()
        {
            DebugMod.TimeScaleActive = true;
            Time.timeScale = DebugMod.CurrentTimeScale;

            On.GameManager.SetTimeScale_float += GameManager_SetTimeScale_1;
            On.QuitToMenu.Start += QuitToMenu_Start;

            _coroutineHooks = new ILHook[FreezeCoroutines.Length];

            foreach ((MethodInfo coro, int idx) in FreezeCoroutines.Select((mi, idx) => (mi, idx)))
            {
                _coroutineHooks[idx] = new ILHook(coro, ScaleFreeze);
            }
            
        }
        
         public void OnDestroy()
        {
            
            foreach (ILHook hook in _coroutineHooks)
                hook.Dispose();

            Time.timeScale = 1;
            DebugMod.CurrentTimeScale = 1f;

            On.GameManager.SetTimeScale_float -= GameManager_SetTimeScale_1;
            On.QuitToMenu.Start -= QuitToMenu_Start;
        }
         
         private readonly MethodInfo[] FreezeCoroutines = (
             from method in typeof(GameManager).GetMethods()
             where method.Name.StartsWith("FreezeMoment")
             where method.ReturnType == typeof(IEnumerator)
             select method.GetCustomAttribute<IteratorStateMachineAttribute>() into attr
             select attr.StateMachineType into type
             select type.GetMethod("MoveNext", BindingFlags.NonPublic | BindingFlags.Instance)
         ).ToArray();

         private ILHook[] _coroutineHooks;
         private void ScaleFreeze(ILContext il)
         {
             var cursor = new ILCursor(il);

             cursor.GotoNext
             (
                 MoveType.After,
                 x => x.MatchLdfld(out _),
                 x => x.MatchCall<Time>("get_unscaledDeltaTime")
             );

             cursor.EmitDelegate<Func<float>>(() => DebugMod.CurrentTimeScale);

             cursor.Emit(OpCodes.Mul);
         }

         private IEnumerator QuitToMenu_Start(On.QuitToMenu.orig_Start orig, QuitToMenu self)
         {
             yield return orig(self);

             _lastRawTimeScale = 1f;
             TimeController.GenericTimeScale = DebugMod.CurrentTimeScale;
         }

         // Vanilla GameManager.SetTimeScale(float) uses timeSlowedCount to stop overlapping hit-pauses
         // (e.g. taking damage while parrying/nail-clashing) from stomping on each other: while more than
         // one is active it clamps the newly requested value against the last requested value via
         // TimeController.GenericTimeScale, since in vanilla that field always holds the last raw value
         // that was requested.
         // Here GenericTimeScale instead always holds newTimeScale * CurrentTimeScale (it's the actual
         // applied scale), so comparing the incoming raw newTimeScale against it mixes scaled and unscaled
         // units. Whenever hit-pauses overlap, that mismatch could clamp to an already-scaled value and
         // then scale it again, corrupting the timescale instead of cleanly restoring it. Track the last
         // raw (unscaled) value ourselves so the clamp stays in vanilla's units, and only apply
         // CurrentTimeScale once, at the end.
         private float _lastRawTimeScale = 1f;

         private void GameManager_SetTimeScale_1(On.GameManager.orig_SetTimeScale_float orig, GameManager self, float newTimeScale)
         {
             if (ReflectionHelper.GetField<GameManager, int>(self, "timeSlowedCount") > 1)
                 newTimeScale = Math.Min(newTimeScale, _lastRawTimeScale);

             newTimeScale = newTimeScale <= 0.01f ? 0f : newTimeScale;
             _lastRawTimeScale = newTimeScale;

             TimeController.GenericTimeScale = newTimeScale * DebugMod.CurrentTimeScale;
         }
    }
}