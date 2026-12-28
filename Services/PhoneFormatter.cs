using System;
using System.Linq;

namespace LessonRecorder.Services
{
    public static class PhoneFormatter
    {
        /// <summary>Только цифры номера.</summary>
        public static string Digits(string input) =>
            new string((input ?? "").Where(char.IsDigit).ToArray());

        /// <summary>Каноничный вид для сравнения: 7XXXXXXXXXX.</summary>
        public static string Canonical(string input)
        {
            string digits = Digits(input);
            if (digits.Length == 11 && (digits[0] == '7' || digits[0] == '8'))
            {
                return "7" + digits.Substring(1);
            }

            return digits.Length == 10 ? "7" + digits : digits;
        }

        /// <summary>
        /// Приводит российский номер к виду +7 (999) 123-45-67.
        /// Нестандартные номера возвращаются как есть.
        /// </summary>
        public static string Normalize(string input)
        {
            string raw = (input ?? "").Trim();
            string canonical = Canonical(raw);

            if (canonical.Length != 11 || canonical[0] != '7')
            {
                return raw;
            }

            string d = canonical.Substring(1);
            return "+7 (" + d.Substring(0, 3) + ") " + d.Substring(3, 3) + "-" + d.Substring(6, 2) + "-" + d.Substring(8, 2);
        }

        public static bool LooksValid(string input)
        {
            int count = Digits(input).Length;
            return count >= 10 && count <= 15;
        }

        public static bool IsSame(string a, string b)
        {
            string ca = Canonical(a);
            return ca.Length >= 10 && ca == Canonical(b);
        }

        /// <summary>Поиск по номеру в любом формате или по тексту.</summary>
        public static bool Matches(string phone, string comment, string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }

            query = query.Trim();
            string queryDigits = Digits(query);

            if (queryDigits.Length >= 3)
            {
                string stored = Digits(phone);
                string storedCanonical = Canonical(phone);
                if (stored.Contains(queryDigits) || storedCanonical.Contains(Canonical(query)) || storedCanonical.Contains(queryDigits))
                {
                    return true;
                }
            }

            return (comment ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || (phone ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
