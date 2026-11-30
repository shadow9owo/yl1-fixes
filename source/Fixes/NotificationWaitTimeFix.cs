using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Collections.Generic;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: UINotificationBox saves a notification's wait time from itself:
    //
    //     notificaciones.Waittime = notificaciones.Waittime;
    //
    // Fix: save the real value:
    //
    //     notificaciones.Waittime = data.waitTime;
    public class NotificationWaitTimeFix : IFix
    {
        public string Name
        {
            get { return "Notification wait time saved"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            TypeDefinition boxType = CecilHelpers.FindType(module, "UINotificationBox");
            FieldDefinition dataField = CecilHelpers.FindField(boxType, "data");
            FieldDefinition waitTimeField = CecilHelpers.FindField(dataField.FieldType.Resolve(), "waitTime");

            bool changed = false;

            foreach (MethodDefinition method in boxType.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                Collection<Instruction> code = method.Body.Instructions;
                ILProcessor il = method.Body.GetILProcessor();

                for (int i = 1; i + 1 < code.Count; i++)
                {
                    if (!CecilHelpers.IsCall(code[i], "get_Waittime") || !CecilHelpers.IsCall(code[i + 1], "set_Waittime"))
                    {
                        continue;
                    }

                    // Before:  ldloc n   ldloc n    callvirt get_Waittime                 callvirt set_Waittime
                    // After:   ldloc n   ldarg.0    ldfld data          ldfld waitTime    callvirt set_Waittime
                    Instruction loadNotification = code[i - 1];
                    Instruction getWaittime = code[i];

                    loadNotification.OpCode = OpCodes.Ldarg_0;
                    loadNotification.Operand = null;
                    getWaittime.OpCode = OpCodes.Ldfld;
                    getWaittime.Operand = dataField;
                    CecilHelpers.InsertAfter(il, getWaittime, il.Create(OpCodes.Ldfld, waitTimeField));

                    changed = true;
                }
            }

            return changed;
        }
    }
}
