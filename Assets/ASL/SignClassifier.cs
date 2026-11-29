using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TensorFlowLite;
using UnityEngine;

namespace Asl
{
    public readonly struct SignScore
    {
        public readonly string Label;
        public readonly float Score;

        public SignScore(string label, float score)
        {
            Label = label;
            Score = score;
        }
    }

    /// <summary>
    /// Runs the signs model (the Kaggle ASL Signs 1st-place architecture) in the TensorFlow Lite
    /// runtime. The word count comes from signs_labels.json: 250 for the original model, 315 for the
    /// retrained one. Inference Engine cannot import this model because it does not implement the IF
    /// operator used by the model's built-in preprocessing.
    /// </summary>
    public sealed class SignClassifier : IDisposable
    {
        static readonly Dictionary<string, string> s_DisplayNames = new Dictionary<string, string>
        {
            { "callonphone", "call on phone" },
            { "frenchfries", "french fries" },
            { "glasswindow", "glass/window" },
            { "haveto", "have to" },
            { "hesheit", "he/she/it" },
            { "icecream", "ice cream" },
            { "minemy", "mine/my" },
            { "thankyou", "thank you" },
            { "weus", "we/us" },
            // Words the retrained model shares with another word, because ASL signs them the same
            // way or close to it (see Training~/vocab.csv).
            { "hello", "hello/hi" },
            { "TV", "TV/television" },
            { "i", "I/me" },
            { "break", "break/broken" },
            { "plate", "plate/dish" },
            { "soft", "soft/gentle" },
        };

        readonly Interpreter m_Interpreter;
        readonly InterpreterOptions m_Options;
        readonly int ClassCount;
        readonly string[] m_Labels;
        readonly float[] m_Scores;

        public SignClassifier()
        {
            var model = Resources.Load<TextAsset>("ASL/signs_model");
            var labels = Resources.Load<TextAsset>("ASL/signs_labels");
            if (model == null || labels == null)
                throw new InvalidOperationException("Missing signs model or labels in Resources/ASL.");

            var matches = Regex.Matches(labels.text, "\"([^\"]+)\"\\s*:\\s*(\\d+)");
            ClassCount = matches.Count;
            m_Labels = new string[ClassCount];
            m_Scores = new float[ClassCount];
            foreach (Match match in matches)
            {
                var raw = match.Groups[1].Value;
                m_Labels[int.Parse(match.Groups[2].Value)] = s_DisplayNames.TryGetValue(raw, out var name) ? name : raw;
            }

            m_Options = new InterpreterOptions { threads = 2 };
            m_Interpreter = new Interpreter(model.bytes, m_Options);
        }

        /// <summary>Classifies one clip and returns the best matches, highest score first.</summary>
        public SignScore[] Classify(IReadOnlyList<float[]> frames, int count)
        {
            var input = new float[frames.Count * HolisticFrameBuilder.ValueCount];
            for (var i = 0; i < frames.Count; i++)
                Array.Copy(frames[i], 0, input, i * HolisticFrameBuilder.ValueCount, HolisticFrameBuilder.ValueCount);

            m_Interpreter.ResizeInputTensor(0, new[] { frames.Count, HolisticFrameBuilder.PointCount, 3 });
            m_Interpreter.AllocateTensors();
            m_Interpreter.SetInputTensorData<float>(0, new ReadOnlySpan<float>(input));
            m_Interpreter.Invoke();
            m_Interpreter.GetOutputTensorData<float>(0, new Span<float>(m_Scores));

            // The model outputs raw scores, so convert them to probabilities.
            var max = float.NegativeInfinity;
            foreach (var score in m_Scores)
                max = Mathf.Max(max, score);
            var total = 0f;
            var probabilities = new float[ClassCount];
            for (var i = 0; i < ClassCount; i++)
            {
                probabilities[i] = Mathf.Exp(m_Scores[i] - max);
                total += probabilities[i];
            }

            var order = new int[ClassCount];
            for (var i = 0; i < ClassCount; i++)
                order[i] = i;
            Array.Sort(order, (a, b) => probabilities[b].CompareTo(probabilities[a]));

            var results = new SignScore[Mathf.Min(count, ClassCount)];
            for (var i = 0; i < results.Length; i++)
                results[i] = new SignScore(m_Labels[order[i]], probabilities[order[i]] / total);
            return results;
        }

        public void Dispose()
        {
            m_Interpreter.Dispose();
            m_Options.Dispose();
        }
    }
}
