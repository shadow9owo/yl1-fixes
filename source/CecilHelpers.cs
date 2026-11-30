using System;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace YoutubersLifeFixes
{
    public static class CecilHelpers
    {
        public static MethodDefinition GetMethod(ModuleDefinition module, string typeName, string methodName)
        {
            TypeDefinition type = module.GetType(typeName);
            if (type == null)
            {
                throw new Exception("Type " + typeName + " not found");
            }

            foreach (MethodDefinition method in type.Methods)
            {
                if (method.Name == methodName)
                {
                    return method;
                }
            }
            throw new Exception(typeName + "." + methodName + " not found");
        }

        public static MethodReference FindCalledMethod(MethodDefinition method, string calledName)
        {
            foreach (Instruction instruction in method.Body.Instructions)
            {
                MethodReference called = instruction.Operand as MethodReference;
                if (called != null && called.Name == calledName)
                {
                    return called;
                }
            }
            throw new Exception(method.Name + ": call to " + calledName + " not found");
        }

        public static bool IsCall(Instruction instruction, string methodName)
        {
            return IsCall(instruction, methodName, null);
        }

        public static bool IsCall(Instruction instruction, string methodName, string declaringTypeName)
        {
            if (instruction.OpCode != OpCodes.Call && instruction.OpCode != OpCodes.Callvirt)
            {
                return false;
            }

            MethodReference called = instruction.Operand as MethodReference;
            if (called == null || called.Name != methodName)
            {
                return false;
            }

            return declaringTypeName == null || called.DeclaringType.Name == declaringTypeName;
        }

        public static int GetEnumValue(TypeDefinition enumType, string memberName)
        {
            foreach (FieldDefinition field in enumType.Fields)
            {
                if (field.Name == memberName)
                {
                    return Convert.ToInt32(field.Constant);
                }
            }
            throw new Exception(enumType.Name + "." + memberName + " not found");
        }
    }
}
