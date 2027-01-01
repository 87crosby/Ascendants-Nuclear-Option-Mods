using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;

namespace AH64E
{
    /// <summary>
    /// Copies every field of one object into another one of the same class: numbers, structures and texts as they are, arrays element by
    /// element into the array that is already there (an array that changes hands as a whole is only handed on). Built once from the class, so a new field is never forgotten and a copy allocates nothing.
    /// </summary>
    static class Snapshot<T> where T:class
    {
        internal static readonly Action<T,T> Copy=Build();
        static Action<T,T> Build()
        {
            var from=Expression.Parameter(typeof(T));var to=Expression.Parameter(typeof(T));
            var steps=new List<Expression>();
            var array=typeof(Array).GetMethod("Copy",new[]{typeof(Array),typeof(Array),typeof(int)});
            foreach(var f in typeof(T).GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic))
            {
                Expression a=Expression.Field(from,f),b=Expression.Field(to,f);
                if(f.FieldType.IsArray && f.IsInitOnly)steps.Add(Expression.Call(array,a,b,Expression.ArrayLength(a)));
                else if(f.FieldType.IsArray || f.FieldType.IsValueType || f.FieldType==typeof(string))steps.Add(Expression.Assign(b,a));
                else throw new NotSupportedException(typeof(T).Name+"."+f.Name+" is shared between the pages");
            }
            return Expression.Lambda<Action<T,T>>(Expression.Block(steps),from,to).Compile();
        }
    }
}
