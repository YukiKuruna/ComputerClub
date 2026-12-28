namespace DomainModel;

// У одного или нескольких мест брони один контакт организатора.
public record BookingContact(string? Name = null, string? Phone = null)
{
    public static string Digits(string text) => new string(text.Where(char.IsAsciiDigit).ToArray());

    public string? Validate(bool required)
    {
        if (string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Phone) && !required)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(Name) || !Name.Any(char.IsLetter) || Name.Trim().Length > 80)
        {
            return "Введите имя клиента или организатора (до 80 символов).";
        }

        string raw = "";

        if (Phone != null)
        {
            raw = Phone.Trim();
        }

        var digits = Digits(raw);

        if (raw.Any(character => !char.IsAsciiDigit(character) && !"+() -".Contains(character)) ||
            raw.LastIndexOf('+') > 0 || raw.StartsWith('+') && !(digits.Length == 11 && digits[0] == '7') ||
            !(digits.Length == 10 || digits.Length == 11 && digits[0] is '7' or '8'))
        {
            return "Укажите телефон: +7 900 000-00-00, 8 900 000-00-00 или 10 цифр.";
        }

        return null;
    }

    public string? NormalizedPhone
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Phone))
            {
                return null;
            }

            return "+7" + Digits(Phone)[^10..];
        }
    }
}
