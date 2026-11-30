using System;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace YoutubersLifeFixes.Fixes
{
    /// <summary>
    /// Bug: UINotificationBox saves a notification's wait time from itself:
    ///
    ///     notificaciones.Waittime = notificaciones.Waittime;
    ///
    /// Fix: save the real value, notificaciones.Waittime = data.waitTime;
    /// </summary>
    public class NotificationWaitTimeFix : IFix
    {
        public string Name
        {
            get { return "Notification wait time saved"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            TypeDefinition boxType = module.GetType("UINotificationBox");
            FieldDefinition dataField = FindField(boxType, "data");
            FieldDefinition waitTimeField = FindField(dataField.FieldType.Resolve(), "waitTime");

            bool changed = false;

            foreach (MethodDefinition method in boxType.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                Mono.Collections.Generic.Collection<Instruction> code = method.Body.Instructions;
                ILProcessor il = method.Body.GetILProcessor();

                for (int i = 1; i + 1 < code.Count; i++)
                {
                    // Before:  ldloc n;  ldloc n;  callvirt get_Waittime;  callvirt set_Waittime
                    // After:   ldloc n;  ldarg.0;  ldfld data;  ldfld waitTime;  callvirt set_Waittime
                    if (!CecilHelpers.IsCall(code[i], "get_Waittime") || !CecilHelpers.IsCall(code[i + 1], "set_Waittime"))
                    {
                        continue;
                    }

                    Instruction loadGetterTarget = code[i - 1];
                    loadGetterTarget.OpCode = OpCodes.Ldarg_0;
                    loadGetterTarget.Operand = null;

                    Instruction getter = code[i];
                    getter.OpCode = OpCodes.Ldfld;
                    getter.Operand = dataField;

                    il.InsertAfter(getter, il.Create(OpCodes.Ldfld, module.ImportReference(waitTimeField)));
                    changed = true;
                }
            }

            return changed;
        }

        private static FieldDefinition FindField(TypeDefinition type, string fieldName)
        {
            foreach (FieldDefinition field in type.Fields)
            {
                if (field.Name == fieldName)
                {
                    return field;
                }
            }
            throw new Exception(type.Name + "." + fieldName + " not found");
        }
    }
}
