// Copyright © 2019-2026 Sergii Artemenko
// 
// This file is part of the Xtate project. <https://xtate.net/>
// 
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU Affero General Public License for more details.
// 
// You should have received a copy of the GNU Affero General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using Serilog.Core;
using Serilog.Events;
using Xtate.DataTypes;
using Xtate.StateMachine;

namespace Xtate.Logging.Serilog.Internal;

public class DestructuringPolicy : IDestructuringPolicy
{
	private const int MaxDepth = 64;

	private static readonly ScalarValue RepeatedList = new(@"...");

#region Interface IDestructuringPolicy

	public bool TryDestructure(object value, ILogEventPropertyValueFactory propertyValueFactory, [NotNullWhen(true)] out LogEventPropertyValue? result)
	{
		switch (value)
		{
			case DataModelValue dataModelValue:
				result = GetLogEventPropertyValue(dataModelValue, []);

				return true;

			case DataModelList list:
				result = GetLogEventPropertyValue(list, []);

				return true;

			case ILazyValue lazyValue:
				result = GetLogEventPropertyValue(lazyValue.Value, []);

				return true;

			case IIdentifier identifier:
				result = new ScalarValue(identifier.Value);

				return true;

			case EventName eventName:
				result = new ScalarValue(eventName.ToString());

				return true;

			case EventDescriptor eventDescriptor:
				result = new ScalarValue(eventDescriptor.ToString());

				return true;

			case IPAddress address:
				result = new ScalarValue(address.ToString());

				return true;

			default:
				result = null;

				return false;
		}
	}

#endregion

	private static LogEventPropertyValue GetLogEventPropertyValue(in DataModelValue value, HashSet<DataModelList> path) =>
		value.Type switch
		{
			DataModelValueType.Undefined => new ScalarValue(value.ToObject()),
			DataModelValueType.Null      => new ScalarValue(value.ToObject()),
			DataModelValueType.String    => new ScalarValue(value.ToObject()),
			DataModelValueType.Number    => new ScalarValue(value.ToObject()),
			DataModelValueType.DateTime  => new ScalarValue(value.ToObject()),
			DataModelValueType.Boolean   => new ScalarValue(value.ToObject()),
			DataModelValueType.List      => GetLogEventPropertyValue(value.AsList(), path),
			_                            => throw new InvalidOperationException()
		};

	/// <summary>A list inside of itself, and one nested too deep, is replaced: following it would overflow the stack.</summary>
	/// <param name="path">The lists that are being read: those around this one.</param>
	private static LogEventPropertyValue GetLogEventPropertyValue(DataModelList list, HashSet<DataModelList> path)
	{
		if (path.Count == MaxDepth || !path.Add(list))
		{
			return RepeatedList;
		}

		// The constructors of the Serilog values read their items at once, so the list is on the path while its items are read.
		var result = GetContent(list, path);

		path.Remove(list);

		return result;
	}

	private static LogEventPropertyValue GetContent(DataModelList list, HashSet<DataModelList> path)
	{
		if (list.GetMetadata() is not null)
		{
			return new StructureValue(EnumerateEntries());
		}

		foreach (var entry in list.Entries)
		{
			if (entry.Key is not null || entry.Metadata is not null)
			{
				return new StructureValue(EnumerateEntries());
			}
		}

		if (list.Count == 0)
		{
			return new StructureValue([]);
		}

		return new SequenceValue(EnumerateValues());

		IEnumerable<LogEventProperty> EnumerateEntries()
		{
			foreach (var entry in list.Entries)
			{
				var name = GetName(entry.Key);

				yield return new LogEventProperty(name, GetLogEventPropertyValue(entry.Value, path));

				if (entry.Metadata is { } entryMetadata)
				{
					yield return new LogEventProperty(name + @":(meta)", GetLogEventPropertyValue(entryMetadata, path));
				}
			}

			if (list.GetMetadata() is { } metadata)
			{
				yield return new LogEventProperty(name: @"(meta)", GetLogEventPropertyValue(metadata, path));
			}
		}

		IEnumerable<LogEventPropertyValue> EnumerateValues()
		{
			foreach (var value in list.Values)
			{
				yield return GetLogEventPropertyValue(value, path);
			}
		}
	}

	private static string GetName(string? key)
	{
		if (key is null)
		{
			return @"(null)";
		}

		if (string.IsNullOrWhiteSpace(key))
		{
			return @"(" + key + @")";
		}

		return key;
	}
}
