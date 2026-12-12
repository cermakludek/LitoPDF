using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using LitoPDF.Elements;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Drawing.Proxy
{
    internal class DebuggingState
    {
        /// <summary>The first element measured since the last reset: the root of the measured tree.</summary>
        internal DebugStackItem? Root { get; private set; }
        private Stack<DebugStackItem> Stack { get; set; }

        public DebuggingState()
        {
            Reset();
        }
        
        [MemberNotNull(nameof(Stack))]
        public void Reset()
        {
            Root = null;
            Stack = new Stack<DebugStackItem>();
        }
        
        public void RegisterMeasure(IElement element, Size availableSpace)
        {
            if (element.GetType() == typeof(Container))
                return;
            
            var item = new DebugStackItem
            {
                Element = element,
                AvailableSpace = availableSpace
            };

            Root ??= item;
            
            if (Stack.Any())
                Stack.Peek().Stack.Add(item);

            Stack.Push(item);
        }

        public void RegisterMeasureResult(IElement element, SpacePlan spacePlan)
        {
            if (element.GetType() == typeof(Container))
                return;
            
            var item = Stack.Pop();

            if (item.Element != element)
                throw new Exception();
            
            item.SpacePlan = spacePlan;
        }
        
        public string BuildTrace()
        {
            var builder = new StringBuilder();
            var nestingLevel = 0;

            // the root is registered by the first measured element, before any layout exception can be thrown
            Traverse(Root ?? throw new InvalidOperationException("No element has been measured yet."));
            return builder.ToString();

            void Traverse(DebugStackItem item)
            {
                var indent = new string(' ', nestingLevel * 4);
                var title = item.Element.GetType().Name;

                if (item.Element is DebugPointer debugPointer)
                {
                    title = debugPointer.Target;
                    title += debugPointer.Highlight ? " 🌟" : string.Empty;
                }
                
                if (item.SpacePlan.Type != SpacePlanType.FullRender)
                    title = "🔥 " + title;

                builder.AppendLine(indent + title);
                builder.AppendLine(indent + new string('-', title.Length));
                
                builder.AppendLine(indent + "Available space: " + item.AvailableSpace);
                builder.AppendLine(indent + "Requested space: " + item.SpacePlan);
                
                foreach (var configuration in GetElementConfiguration(item.Element))
                    builder.AppendLine(indent + configuration);

                builder.AppendLine();
                
                nestingLevel++;
                item.Stack.ToList().ForEach(Traverse);
                nestingLevel--;
            }
        }

        /// <summary>The public settings of an element ("Min Height: 400"), for traces and layout exception messages.</summary>
        internal static IEnumerable<string> GetElementConfiguration(IElement element)
        {
            if (element is DebugPointer)
                return Enumerable.Empty<string>();

            return element
                .GetType()
                .GetProperties()
                .Select(x => new
                {
                    Property = x.Name.PrettifyName(),
                    Value = x.GetValue(element)
                })
                .Where(x => !(x.Value is IElement))
                .Where(x => x.Value is string || !(x.Value is IEnumerable))
                .Where(x => !(x.Value is TextStyle))
                .Select(x => $"{x.Property}: {FormatValue(x.Value)}");

            static string FormatValue(object? value)
            {
                const int maxLength = 100;

                var text = value?.ToString() ?? "-";

                if (text.Length < maxLength)
                    return text;

                return text.AsSpan(0, maxLength).ToString() + "...";
            }
        }
    }
}
