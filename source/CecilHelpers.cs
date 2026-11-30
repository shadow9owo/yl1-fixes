using System;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace YoutubersLifeFixes
{
    //self explanatory
    public static class CecilHelpers
    {
        public static TypeDefinition FindType(ModuleDefinition module, string typeName)
        {
            TypeDefinition type = module.GetType(typeName);
            if (type == null)
            {
                throw new Exception("Type " + typeName + " not found");
            }
            return type;
        }

        // Finds a type in one of the DLLs the game references, e.g. "UnityEngine.Canvas".
        public static TypeDefinition FindReferencedType(ModuleDefinition module, string fullName)
        {
            foreach (AssemblyNameReference reference in module.AssemblyReferences)
            {
                AssemblyDefinition assembly = module.AssemblyResolver.Resolve(reference);
                if (assembly == null)
                {
                    continue;
                }

                TypeDefinition type = assembly.MainModule.GetType(fullName);
                if (type != null)
                {
                    return type;
                }
            }
            throw new Exception("Type " + fullName + " not found in the game's referenced DLLs");
        }

        // Finds a method by name and parameter types, e.g. ("RectangleContainsScreenPoint", "RectTransform", "Vector2", "Camera").
        public static MethodDefinition FindMethod(TypeDefinition type, string methodName, params string[] parameterTypeNames)
        {
            foreach (MethodDefinition method in type.Methods)
            {
                if (method.Name != methodName || method.Parameters.Count != parameterTypeNames.Length)
                {
                    continue;
                }

                bool parametersMatch = true;
                for (int i = 0; i < parameterTypeNames.Length; i++)
                {
                    if (method.Parameters[i].ParameterType.Name != parameterTypeNames[i])
                    {
                        parametersMatch = false;
                    }
                }

                if (parametersMatch)
                {
                    return method;
                }
            }
            throw new Exception(type.Name + "." + methodName + " not found");
        }

        public static TypeDefinition FindNestedType(TypeDefinition type, string nestedName)
        {
            foreach (TypeDefinition nested in type.NestedTypes)
            {
                if (nested.Name == nestedName)
                {
                    return nested;
                }
            }
            throw new Exception(type.Name + "." + nestedName + " not found");
        }

        public static FieldDefinition FindField(TypeDefinition type, string fieldName)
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

        public static MethodDefinition FindMethod(ModuleDefinition module, string typeName, string methodName)
        {
            TypeDefinition type = FindType(module, typeName);
            foreach (MethodDefinition method in type.Methods)
            {
                if (method.Name == methodName)
                {
                    return method;
                }
            }
            throw new Exception(typeName + "." + methodName + " not found");
        }

        // Finds a method on a type or any of its base types (e.g. a Unity method on a game subclass).
        public static MethodDefinition FindMethodInBaseTypes(TypeReference startType, string methodName, int parameterCount)
        {
            TypeDefinition type = startType.Resolve();
            while (type != null)
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (method.Name == methodName && method.Parameters.Count == parameterCount)
                    {
                        return method;
                    }
                }
                type = type.BaseType == null ? null : type.BaseType.Resolve();
            }
            throw new Exception(startType.Name + "." + methodName + " not found");
        }

        // Finds a method that method calls, e.g. "get_Id".
        public static MethodReference FindCalledMethod(MethodDefinition method, string calledName)
        {
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if (IsCall(instruction, calledName))
                {
                    return (MethodReference)instruction.Operand;
                }
            }
            throw new Exception(method.Name + ": call to " + calledName + " not found");
        }

        public static int GetEnumValue(TypeDefinition enumType, string memberName)
        {
            return Convert.ToInt32(FindField(enumType, memberName).Constant);
        }

        // ---- recognising instructions ----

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

            MethodReference called = (MethodReference)instruction.Operand;
            if (called.Name != methodName)
            {
                return false;
            }

            return declaringTypeName == null || called.DeclaringType.Name == declaringTypeName;
        }

        public static bool IsFieldLoad(Instruction instruction, string fieldName)
        {
            FieldReference field = instruction.Operand as FieldReference;
            return instruction.OpCode == OpCodes.Ldfld && field != null && field.Name == fieldName;
        }

        public static bool ContainsCall(MethodDefinition method, string methodName)
        {
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if (IsCall(instruction, methodName))
                {
                    return true;
                }
            }
            return false;
        }

        // ---- editing ----

        // Inserts the instructions, in order, right before target.
        public static void InsertBefore(ILProcessor il, Instruction target, params Instruction[] instructions)
        {
            foreach (Instruction instruction in instructions)
            {
                il.InsertBefore(target, instruction);
            }
        }

        // Inserts the instructions, in order, right after target.
        public static void InsertAfter(ILProcessor il, Instruction target, params Instruction[] instructions)
        {
            Instruction previous = target;
            foreach (Instruction instruction in instructions)
            {
                il.InsertAfter(previous, instruction);
                previous = instruction;
            }
        }
    }
}
