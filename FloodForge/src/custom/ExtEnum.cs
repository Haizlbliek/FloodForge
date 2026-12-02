using System.Runtime.CompilerServices;
using System.Threading;

public class ExtEnum<T> where T : ExtEnum<T> {
	private static readonly Dictionary<string, T> _values = [];
	private static readonly Lock _lock = new();

	public static IEnumerable<T> All => _values.Values;

	public string Id { get; }
	public int Index { get; }

	public bool Registered => this.Index != -1;

	public static bool IsRegistered(string id) {
		lock (_lock) {
			return _values.ContainsKey(id);
		}
	}

	public static bool TryGet(string id, out T? value) {
		lock (_lock) {
			return _values.TryGetValue(id, out value);
		}
	}

	public static T Get(string id) {
		lock (_lock) {
			if (_values.TryGetValue(id, out T? value)) {
				return value;
			}

			throw new KeyNotFoundException(
				$"No {typeof(T).Name} registered with id '{id}'."
			);
		}
	}

	public ExtEnum(string id, bool register = false) {
		this.Id = id;

		lock (_lock) {
			if (_values.TryGetValue(id, out T? existing)) {
				this.Index = existing.Index;
			}
			else if (register) {
				this.Index = _values.Count;
				_values.Add(this.Id, (T) this);
			}
			else {
				this.Index = -1;
			}
		}
	}

	protected static T Register([CallerMemberName] string id = "") {
		return (T) Activator.CreateInstance(typeof(T), id, true)!;
	}

	public override bool Equals(object? obj) => obj is T other && this.Equals(other);

	public virtual bool Equals(T other) => other is not null && this.Id == other.Id;

	public override int GetHashCode() => HashCode.Combine(this.Id);

	public static bool operator ==(ExtEnum<T> left, ExtEnum<T> right) => Equals(left, right);
	public static bool operator !=(ExtEnum<T> left, ExtEnum<T> right) => !Equals(left, right);

	public override string ToString() => this.Id;
}